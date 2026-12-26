namespace Squagle.Study;

public sealed partial class StudyRecord
{
    /// <summary>Changes a mistake's state and day only if its state is another one now, so its place in the reviews isn't lost.</summary>
    public void MoveMistake(long id, MistakeState state, DateOnly due) =>
        Run("UPDATE mistakes SET state = $s, due = $d WHERE id = $id AND state <> $s", ("$s", Word(state)), ("$d", Text(due)), ("$id", id));

    /// <summary>"Not a mistake": it stays on record as that, so it isn't flagged or told to Claude again.</summary>
    public void DismissSlip(string notebook, string page, string before, string after) => Run("""
        UPDATE mistakes SET state = 'dismissed' WHERE line_before = $a AND line_after = $b
        AND problem IN (SELECT id FROM problems WHERE notebook = $n AND page = $p)
        """, ("$a", before), ("$b", after), ("$n", notebook), ("$p", page));

    /// <summary>A flagged line turned out to be misread: the slip never happened.</summary>
    public void RemoveSlip(string notebook, string page, string before, string after) => Run("""
        DELETE FROM mistakes WHERE line_before = $a AND line_after = $b
        AND problem IN (SELECT id FROM problems WHERE notebook = $n AND page = $p)
        """, ("$a", before), ("$b", after), ("$n", notebook), ("$p", page));
}
