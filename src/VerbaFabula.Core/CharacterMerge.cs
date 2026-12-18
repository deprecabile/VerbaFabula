using System.Globalization;
using System.Text;

namespace VerbaFabula.Core;

public sealed record CharacterConflict(int Start, string Current, string Proposed);

public sealed record CharacterMerge(string Text, CharacterConflict[] Conflicts)
{
    private sealed record Change(int Start, int End, string Replacement, bool FromAgent);

    // All offsets refer to the same initial draft. Group overlapping changes transitively,
    // keeping the player's rendering of each disputed range until they choose.
    public static CharacterMerge Combine(string original, string player, string proposal)
    {
        if (player == original || player == proposal) return new(proposal, []);
        if (proposal == original) return new(player, []);
        var changes = Changes(original, player, false).Concat(Changes(original, proposal, true))
            .OrderBy(x => x.Start).ThenBy(x => x.End).ToArray();
        var output = new StringBuilder();
        var conflicts = new List<CharacterConflict>();
        int position = 0;
        for (int i = 0; i < changes.Length;)
        {
            int start = changes[i].Start, end = changes[i].End;
            output.Append(original, position, start - position);
            int next = i + 1;
            while (next < changes.Length && (changes[next].Start < end ||
                (start == end && changes[next].Start == start && changes[next].End == start)))
                end = Math.Max(end, changes[next++].End);

            if (next == i + 1) output.Append(changes[i].Replacement);
            else
            {
                string mine = Render(false), theirs = Render(true);
                if (mine != theirs) conflicts.Add(new(output.Length, mine, theirs));
                output.Append(mine);
            }
            position = end;
            i = next;

            string Render(bool agent)
            {
                int offset = start;
                var text = new StringBuilder();
                for (int n = i; n < next; n++)
                {
                    var c = changes[n];
                    if (c.FromAgent != agent) continue;
                    text.Append(original, offset, c.Start - offset).Append(c.Replacement);
                    offset = c.End;
                }
                return text.Append(original, offset, end - offset).ToString();
            }
        }
        return new(output.Append(original.AsSpan(position)).ToString(), [.. conflicts]);
    }

    // Follow edits made while a conflict is visible. An edit inside an alternative
    // expands the disputed range instead of letting stale offsets replace other text.
    public static CharacterConflict[] Rebase(string previous, string current, CharacterConflict[] pending)
    {
        if (pending.Length == 0 || previous == current) return pending;
        var edits = Changes(previous, current, false).ToArray();
        var result = new List<CharacterConflict>();
        int cursor = 0, shift = 0;
        for (int i = 0; i < pending.Length;)
        {
            var first = pending[i];
            int start = first.Start, end = start + first.Current.Length;
            while (cursor < edits.Length && edits[cursor].End <= start && edits[cursor].Start < start)
            {
                var old = edits[cursor++];
                shift += old.Replacement.Length - (old.End - old.Start);
            }

            // One replacement can span multiple adjacent choices. Join just that
            // group, keeping all other player edits outside the proposed range.
            int next = i + 1, delta = 0;
            while (cursor < edits.Length && (edits[cursor].Start < end || edits[cursor].Start == start))
            {
                var edit = edits[cursor++];
                start = Math.Min(start, edit.Start);
                end = Math.Max(end, edit.End);
                delta += edit.Replacement.Length - (edit.End - edit.Start);
                while (next < pending.Length && pending[next].Start < end)
                {
                    var item = pending[next++];
                    end = Math.Max(end, item.Start + item.Current.Length);
                }
            }

            var proposal = new StringBuilder(previous[start..end]);
            for (int j = next - 1; j >= i; j--)
            {
                var item = pending[j];
                proposal.Remove(item.Start - start, item.Current.Length).Insert(item.Start - start, item.Proposed);
            }
            int left = start + shift;
            shift += delta;
            string mine = current[left..(end + shift)], theirs = proposal.ToString();
            if (mine != theirs) result.Add(new(left, mine, theirs));
            i = next;
        }
        return [.. result];
    }

    // Tokenize words as units so two different spellings of a name are never spliced.
    // CJK and emoji are split on text-element boundaries. Bound the LCS matrix for
    // long rewrites, falling back to one conservative replacement of the changed span.
    private static List<int> Boundaries(string text)
    {
        List<int> offsets = [];
        bool word = false;
        foreach (var i in StringInfo.ParseCombiningCharacters(text))
        {
            bool next = char.IsLetterOrDigit(text[i]) && text[i] < 0x2e80;
            if (!next || !word) offsets.Add(i);
            word = next;
        }
        offsets.Add(text.Length);
        return offsets;
    }

    private static IEnumerable<Change> Changes(string a, string b, bool agent)
    {
        var x = Boundaries(a);
        var y = Boundaries(b);
        bool Same(int i, int j) => a.AsSpan(x[i], x[i + 1] - x[i]).SequenceEqual(b.AsSpan(y[j], y[j + 1] - y[j]));
        int first = 0, m = x.Count - 1, n = y.Count - 1;
        while (first < m && first < n && Same(first, first)) first++;
        while (m > first && n > first && Same(m - 1, n - 1)) { m--; n--; }
        if (m == first || n == first || (long)(m - first) * (n - first) > 4_000_000)
        {
            if (m != first || n != first) yield return new(x[first], x[m], b[y[first]..y[n]], agent);
            yield break;
        }
        var lengths = new int[m - first + 1, n - first + 1];
        for (int i = m - 1; i >= first; i--)
            for (int j = n - 1; j >= first; j--)
            {
                int u = i - first, v = j - first;
                lengths[u, v] = Same(i, j) ? 1 + lengths[u + 1, v + 1] :
                    Math.Max(lengths[u + 1, v], lengths[u, v + 1]);
            }

        int p = first, q = first;
        while (p < m || q < n)
        {
            if (p < m && q < n && Same(p, q)) { p++; q++; continue; }
            int start = p, other = q;
            while (p < m || q < n)
            {
                if (p < m && q < n && Same(p, q)) break;
                if (q == n || p < m && lengths[p - first + 1, q - first] >= lengths[p - first, q - first + 1]) p++;
                else q++;
            }
            yield return new(x[start], x[p], b[y[other]..y[q]], agent);
        }
    }
}
