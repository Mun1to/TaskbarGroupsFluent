using TaskbarGroups.Core;
using Xunit;

public class EditHistoryTests
{
    private sealed record State(string Name, string Apps = "");

    // Letters of a name are undone together; the apps, one change at a time.
    private static EditHistory<State> New(string name = "", string apps = "")
        => new(new State(name, apps), (a, b) => a == b,
            (before, last, now) => before.Apps == last.Apps && last.Apps == now.Apps);

    [Fact]
    public void EachChangeIsUndoneAndDoneAgainInOrder()
    {
        var history = New("G");
        Assert.False(history.CanUndo);
        Assert.Null(history.Undo());

        history.Note(new State("G", "a"));
        history.Note(new State("G", "a,b"));
        Assert.Equal("a", history.Undo().Apps);
        Assert.Equal("", history.Undo().Apps);
        Assert.False(history.CanUndo);
        Assert.Equal("a", history.Redo().Apps);
        Assert.Equal("a,b", history.Redo().Apps);
        Assert.False(history.CanRedo);
        Assert.Null(history.Redo());
    }

    [Fact]
    public void NothingChangedIsNoStep()
    {
        var history = New("G", "a");
        Assert.False(history.Note(new State("G", "a")));
        Assert.False(history.CanUndo);
    }

    [Fact]
    public void ANameIsUndoneWholeAndNotLetterByLetter()
    {
        var history = New(apps: "a");
        foreach (string typed in new[] { "J", "Ju", "Jue", "Juegos" }) history.Note(new State(typed, "a"));
        history.Note(new State("Juegos", "a,b"));
        history.Note(new State("Juegos 2", "a,b"));
        Assert.Equal(new State("Juegos", "a,b"), history.Undo());
        Assert.Equal(new State("Juegos", "a"), history.Undo());
        Assert.Equal(new State("", "a"), history.Undo());
    }

    [Fact] // Going back and typing again must not eat the place gone back to.
    public void TypingAfterAnUndoIsAChangeOfItsOwn()
    {
        var history = New();
        history.Note(new State("One"));
        history.Note(new State("One", "a"));
        history.Undo();
        history.Note(new State("One two"));
        Assert.False(history.CanRedo);
        Assert.Equal("One", history.Undo().Name);
        Assert.Equal("", history.Undo().Name);
    }

    [Fact]
    public void ItRemembersSoManyAndNoMore()
    {
        var history = New("G");
        for (int i = 1; i <= EditHistory<State>.MostSteps + 20; i++) history.Note(new State("G", i.ToString()));
        int back = 0;
        while (history.Undo() is not null) back++;
        Assert.Equal(EditHistory<State>.MostSteps, back);
        Assert.Equal("20", history.Now.Apps);
    }
}
