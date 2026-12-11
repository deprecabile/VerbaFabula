using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace VerbaFabula.Core;

internal sealed partial class CampaignFileSync
{
    // Offline checks may interrupt one logical flow at the durable commit boundary.
    internal static AsyncLocal<Action<string>?> StateCheckpoint { get; } = new();

    private sealed record Operation(string Path, string? Before, string? After, string? Payload);
    private sealed record Confirmation(Guid CampaignId, int Revision, string MetadataHash, List<Operation> Operations,
        string? Checksum = null)
    {
        // Include the operation list itself, so losing a whole entry (including
        // a deletion with no payload) cannot produce a valid partial commit.
        internal Confirmation Seal()
        {
            var bytes = JsonSerializer.SerializeToUtf8Bytes(this with { Checksum = null }, SettingPackage.Json);
            return this with { Checksum = Convert.ToHexString(SHA256.HashData(bytes)) };
        }
    }

    private sealed class Journal(string root)
    {
        private static readonly JsonSerializerOptions Format = new(SettingPackage.Json)
        {
            AllowDuplicateProperties = false, PropertyNameCaseInsensitive = false,
            RespectRequiredConstructorParameters = true, UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
        };

        private readonly string state = Path.Combine(root, State);
        private string Folder { get; } = Path.Combine(root, ".transazione");
        internal bool Exists
        {
            get
            {
                SettingPackage.RejectLink(Folder);
                try
                {
                    if (!File.GetAttributes(Folder).HasFlag(FileAttributes.Directory)) throw Invalid();
                    return true;
                }
                catch (FileNotFoundException) { return false; }
                catch (DirectoryNotFoundException) { return false; }
            }
        }
        private string Payloads => Path.Combine(Folder, "dati");
        private string Manifest => Path.Combine(Folder, "confermata.json");
        private string Target(string name) => Path.Combine(state, name);
        private string Payload(Operation op) => Path.Combine(Payloads, op.Payload!);
        private Confirmation? pending;
        private Dictionary<string, string> physical = [];
        private readonly HashSet<string> directories = new(StringComparer.Ordinal);

        private static InvalidDataException Invalid() =>
            new("La transazione del salvataggio è incompleta, danneggiata o estranea alla campagna.");

        private static void ValidatePath(string name)
        {
            if (name is MetadataFile or HistoryFile) return;
            if (!string.IsNullOrEmpty(name) && name.StartsWith("wiki/", StringComparison.Ordinal))
                CampaignWiki.ValidatePagePath(name[5..]);
            else if (name is null || !Regex.IsMatch(name, @"\Atrame/trama_[A-Za-z0-9_-]{1,120}\.json\z"))
                throw Invalid();
        }

        private Dictionary<string, string> Scan()
        {
            directories.Clear();
            SettingPackage.RejectLink(state);
            var sources = new Dictionary<string, string>(StringComparer.Ordinal);
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            void Visit(string folder, string prefix)
            {
                foreach (var entry in new DirectoryInfo(folder).EnumerateFileSystemInfos())
                {
                    var name = prefix + entry.Name;
                    if (entry.Attributes.HasFlag(FileAttributes.ReparsePoint) || !names.Add(name))
                        throw new InvalidDataException("Collegamento o nome duplicato nello stato della campagna.");
                    if (entry is DirectoryInfo)
                    {
                        if (name.StartsWith("wiki/", StringComparison.Ordinal))
                            CampaignWiki.ValidateName(name[5..], isDirectory: true);
                        else if (name is not ("wiki" or "trame")) throw Invalid();
                        directories.Add(name);
                        Visit(entry.FullName, name + "/");
                    }
                    else
                    {
                        ValidatePath(name);
                        sources.Add(name, entry.FullName);
                    }
                }
            }
            Visit(state, "");
            if (!names.Contains("wiki")) throw new InvalidDataException("La wiki manca da questo salvataggio.");
            if (!names.Contains("trame")) throw new InvalidDataException("Le trame mancano da questo salvataggio.");
            return sources;
        }

        private static bool ValidKey(string name) => Guid.TryParseExact(name, "N", out _);

        private bool CheckFolder()
        {
            if (!Exists) return false;
            bool confirmed = false;
            foreach (var entry in new DirectoryInfo(Folder).EnumerateFileSystemInfos())
            {
                if (entry.Attributes.HasFlag(FileAttributes.ReparsePoint)) throw Invalid();
                if (entry is DirectoryInfo && entry.Name == "dati")
                {
                    foreach (var item in new DirectoryInfo(Payloads).EnumerateFileSystemInfos())
                    {
                        if (item is not FileInfo || !ValidKey(item.Name)) throw Invalid();
                        using var file = FileContent.OpenRead(item.FullName);
                    }
                }
                else if (entry is not FileInfo || entry.Name != "confermata.json") throw Invalid();
                else confirmed = true;
            }
            return confirmed;
        }

        internal void PrepareWrite(CampaignData data)
        {
            if (Exists)
            {
                CheckRevision(data, Recover());
                return;
            }

            // Without an overlay the last read already supplies the physical preimages.
            // Verify each one against disk just before commit, without deserializing a
            // second copy of the wiki and history while preparing the new documents.
            CheckRevision(data, ReadMetadata(Target(MetadataFile)));
            physical = new(data.CommittedFiles!);
        }

        internal CampaignData Recover()
        {
            var confirmed = CheckFolder();
            var sources = Scan();
            if (confirmed)
            {
                try
                {
                    using var stream = FileContent.OpenRead(Manifest);
                    pending = Decode<Confirmation>(stream, Format);
                    if (pending != pending.Seal()) throw Invalid();
                }
                catch (JsonException) { throw Invalid(); }
                RequireManifest();
                Overlay(pending, sources);
            }
            var data = ReadContents(sources);
            if (pending != null && (pending.CampaignId != data.CampaignId || pending.Revision != data.Revision ||
                pending.MetadataHash != data.CommittedFiles![MetadataFile])) throw Invalid();

            physical = new(data.CommittedFiles!);
            if (pending != null)
            {
                foreach (var op in pending.Operations)
                    Record(physical, op.Path, Current(op));
                Apply();
            }
            Clean();
            return data;
        }

        private static void Record(Dictionary<string, string> map, string key, string? value)
        {
            if (value == null) map.Remove(key);
            else map[key] = value;
        }

        private string? Current(Operation op)
        {
            var target = Target(op.Path);
            SettingPackage.RejectLink(target);
            var hash = File.Exists(target) ? Digest(target) : null;
            if (Directory.Exists(target) || hash != op.Before && hash != op.After)
                throw Conflict();
            return hash;
        }

        private static bool ValidHash(string? hash) =>
            hash is null || Regex.IsMatch(hash, @"\A[0-9A-F]{64}\z");

        // A crash may have left any subset applied. Validate every preimage and
        // every payload before mutating a single destination, including deletes.
        private void Overlay(Confirmation journal, Dictionary<string, string> sources)
        {
            if (journal.Operations is not { Count: > 0 } || !sources.ContainsKey(MetadataFile)) throw Invalid();
            var metadata = ReadMetadata(Target(MetadataFile));
            if (metadata.CampaignId != journal.CampaignId || metadata.Revision > journal.Revision) throw Invalid();
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var payloads = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var op in journal.Operations)
            {
                if (op == null || !names.Add(op.Path) || !ValidHash(op.Before) || !ValidHash(op.After) ||
                    op.Before == op.After || (op.Payload == null) != (op.After == null)) throw Invalid();
                ValidatePath(op.Path);
                // Refuse case-only renames, short-name aliases and files used
                // as parent folders. A blocked delete may survive several saves.
                for (int i = op.Path.IndexOf('/'); i >= 0; i = op.Path.IndexOf('/', i + 1))
                {
                    var parent = op.Path[..i];
                    if (!directories.Contains(parent) && Path.Exists(Target(parent))) throw Conflict();
                }
                if (op.Payload != null && (!ValidKey(op.Payload) || !payloads.Add(op.Payload))) throw Invalid();
            }
            ForFiles(journal.Operations, op =>
            {
                if ((Current(op) != null) != sources.ContainsKey(op.Path)) throw Conflict();
                VerifyPayload(op);
            });
            foreach (var op in journal.Operations)
            {
                if (op.Payload == null) sources.Remove(op.Path);
                else sources[op.Path] = Payload(op);
            }
        }

        private void VerifyPayload(Operation op)
        {
            if (op.Payload == null) return;
            try
            {
                if (Digest(Payload(op)) != op.After) throw Invalid();
            }
            catch (FileNotFoundException) { throw Invalid(); }
            catch (DirectoryNotFoundException) { throw Invalid(); }
        }

        internal CampaignData Commit(CampaignData data, Dictionary<string, FileContent> desired, CancellationToken ct)
        {
            var baseline = new Dictionary<string, string>();
            var changes = new List<Operation>();
            var previous = pending?.Operations.ToDictionary(op => op.Path);
            try
            {
                foreach (var name in physical.Keys.Except(desired.Keys))
                    changes.Add(new(name, physical[name], null, null));

                var staged = MapFiles(desired, entry =>
                {
                    var (name, content) = entry;
                    var before = physical.GetValueOrDefault(name);
                    if (before != null && content.Matches(Target(name)))
                        return (name, hash: before, change: (Operation?)null);
                    if (previous?.GetValueOrDefault(name) is { Payload: not null } old && content.Matches(Payload(old)))
                        return (name, hash: old.After!, change: old);

                    var key = Guid.NewGuid().ToString("N");
                    string path = Path.Combine(Payloads, key);
                    content.WriteNew(path, durable: true);
                    var after = Digest(path);
                    return (name, hash: after, change: new Operation(name, before, after, key));
                }, ct);
                foreach (var (name, hash, change) in staged)
                {
                    baseline.Add(name, hash);
                    if (change != null) changes.Add(change);
                }
                StateCheckpoint.Value?.Invoke("after-staging");
                var next = new Confirmation(data.CampaignId, data.Revision, baseline[MetadataFile], changes).Seal();
                Publish(next, () =>
                {
                    StateCheckpoint.Value?.Invoke("before-confirm");
                    ct.ThrowIfCancellationRequested();
                    var sources = Scan();
                    if (sources.Count != physical.Count) throw Conflict();
                    ForFiles(sources, pair =>
                    {
                        if (physical.GetValueOrDefault(pair.Key) != Digest(pair.Value)) throw Conflict();
                    }, ct);
                    if (pending is not null)
                        Overlay(pending, new(sources));
                    Overlay(next, sources);
                    ct.ThrowIfCancellationRequested();
                });
                pending = next;
            }
            catch
            {
                Clean();
                throw;
            }

            StateCheckpoint.Value?.Invoke("after-confirm");
            RequireManifest();
            ForFiles(pending.Operations, VerifyPayload);
            Apply();
            Clean();
            return data with { CommittedFiles = baseline };
        }

        private void Publish(Confirmation journal, Action? verify = null)
        {
            string temp = Path.Combine(Payloads, Guid.NewGuid().ToString("N"));
            var content = FileContent.Json(journal, Format);
            content.WriteNew(temp, durable: true);
            verify?.Invoke();
            if (!content.Matches(temp)) throw Invalid();
            RequireManifest();
            File.Move(temp, Manifest, overwrite: true);
        }

        private void RequireManifest()
        {
            SettingPackage.RejectLink(Manifest);
            if (pending != null)
            {
                if (!FileContent.Json(pending, Format).Matches(Manifest)) throw Conflict();
                return;
            }
            try { File.GetAttributes(Manifest); }
            catch (FileNotFoundException) { return; }
            catch (DirectoryNotFoundException) { return; }
            throw Conflict();
        }

        private void Apply()
        {
            var remaining = new List<Operation>();
            var operations = pending!.Operations;
            var documents = operations.Where(op => op.Path != MetadataFile).ToArray();
            var applied = MapFiles(documents, ApplyOne);
            for (int i = 0; i < documents.Length; i++)
                RecordResult(documents[i], applied[i]);
            // The manifest is already committed. Publish metadata only after every
            // document has either been applied or recorded as still pending.
            if (operations.SingleOrDefault(op => op.Path == MetadataFile) is { } metadata)
                RecordResult(metadata, ApplyOne(metadata));

            void RecordResult(Operation op, bool success)
            {
                if (success) Record(physical, op.Path, op.After);
                else remaining.Add(op);
            }

            bool ApplyOne(Operation op)
            {
                try
                {
                    if (Current(op) != op.After)
                    {
                        if (op.Payload == null) File.Delete(Target(op.Path));
                        else
                        {
                            FileContent.Read(Payload(op)).Replace(Target(op.Path), Payloads, temp =>
                            {
                                if (Digest(temp) != op.After) throw Invalid();
                                if (Current(op) != op.Before) throw Conflict();
                            });
                        }
                        StateCheckpoint.Value?.Invoke("applied:" + op.Path);
                    }
                    return true;
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                {
                    // A blocked destination can wait, but the committed data must still
                    // be readable and the on-disk version must match its precondition.
                    VerifyPayload(op);
                    Current(op);
                    return false;
                }
            }
            if (remaining.Count == pending.Operations.Count) return;

            // Retire payloads only after publishing the shorter list. A failed
            // compaction leaves an idempotent, still valid confirmation on disk.
            try
            {
                if (remaining.Count == 0)
                {
                    RequireManifest();
                    File.Delete(Manifest);
                    pending = null;
                }
                else
                {
                    var compact = (pending with { Operations = remaining }).Seal();
                    Publish(compact);
                    pending = compact;
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        private void Clean()
        {
            if (!Directory.Exists(Folder)) return;
            StateCheckpoint.Value?.Invoke("before-cleanup");
            try
            {
                // Never vacuum payloads belonging to a replaced or unreadable manifest.
                RequireManifest();
                var keep = pending?.Operations.Select(op => op.Payload).ToHashSet(StringComparer.OrdinalIgnoreCase);
                SettingPackage.RejectLink(Payloads);
                if (Directory.Exists(Payloads))
                {
                    foreach (var path in Directory.EnumerateFiles(Payloads))
                    {
                        var key = Path.GetFileName(path);
                        if (ValidKey(key) && keep?.Contains(key) != true)
                        {
                            using (FileContent.OpenRead(path)) { }
                            File.Delete(path);
                        }
                    }
                    if (!Directory.EnumerateFileSystemEntries(Payloads).Any()) Directory.Delete(Payloads);
                }
                if (!Directory.EnumerateFileSystemEntries(Folder).Any()) Directory.Delete(Folder);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
