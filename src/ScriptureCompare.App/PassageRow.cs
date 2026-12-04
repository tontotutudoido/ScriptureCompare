using System.Linq;
using ScriptureCompare.Core;

namespace ScriptureCompare.App;

public sealed class PassageRow
{
    public PassageRow(PassageBlock block, PassageSelection selection, int position)
    {
        Block = block;
        Selection = selection;
        Position = position;
    }

    public PassageBlock Block { get; }

    public PassageSelection Selection { get; }

    public int Position { get; }

    public string Reference => Selection.Reference;

    public string Translation => Block.Snapshot?.BibleTitle ?? string.Empty;

    public string Body => string.Join(" ", Selection.Verses.Select(verse => $"{verse.Label} {verse.Text}"));
}
