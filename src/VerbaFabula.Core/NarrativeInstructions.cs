namespace VerbaFabula.Core;

public sealed class NarrativeInstructions(string directory)
{
    private readonly string root = Path.GetFullPath(directory);

    // Read at each request so edits also apply to a running game and a resumed GM session.
    public string Read(AgentRole role)
    {
        var file = role switch
        {
            AgentRole.GameMaster => "game-master.md",
            AgentRole.Author => "autore.md",
            AgentRole.Advisor => "consulente.md",
            AgentRole.WikiCurator => "curatore.md",
            _ => throw new ArgumentOutOfRangeException(nameof(role))
        };
        return Compose(file);
    }

    public string ReadCharacterCreation() => Compose("creazione-personaggio.md");

    public string ReadIdeation() => Compose("ideazione.md");

    private string Compose(string file) =>
        string.Join("\n\n", ReadFile("comuni.md"), ReadFile("wiki.md"), ReadFile(file));

    private string ReadFile(string name)
    {
        var path = Path.Combine(root, name);
        string text;
        try
        {
            text = File.ReadAllText(path).Trim();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new InvalidDataException($"Impossibile leggere il prompt {path}. Controlla che il file sia presente e accessibile.", ex);
        }
        if (text.Length == 0)
            throw new InvalidDataException($"Il prompt {path} è vuoto.");
        return text;
    }
}
