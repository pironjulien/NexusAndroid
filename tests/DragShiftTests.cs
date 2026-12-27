namespace NexusAndroid.Tests.Gestures;

/// <summary>Where a drop target went once the lifted item made the home screen shrink: same words, one scale and one shift.</summary>
public sealed class DragShiftTests
{
    private static OcrLine Word(string text, double x, double y) => new(text, (int)x - 60, (int)y - 15, (int)x + 60, (int)y + 15);
    // The four rows of labels of a home screen, as measured on the emulator: everything at 0.8, around (540, 1243).
    private static readonly (string Text, int X, int Y)[] Labels =
        [("Trains", 162, 770), ("Slides", 666, 770), ("Flashlight", 162, 1084), ("Movies", 918, 1084), ("Music", 414, 1398), ("Notes", 918, 1398), ("Puzzles", 162, 1712), ("Hotels", 666, 1712)];
    private static readonly List<OcrLine> Before = [.. Labels.Select(l => Word(l.Text, l.X, l.Y)), Word("Search", 540, 2210)];
    private static (double X, double Y) Shrunk(double x, double y) => (540 + (x - 540) * 0.8, 1243 + (y - 1243) * 0.8);
    private static List<OcrLine> After() => [.. Labels.Select(l => { var (x, y) = Shrunk(l.X, l.Y); return Word(l.Text, x, y); }), Word("Search", 540, 2210), Word("Remove", 340, 285)];

    [Theory]
    [InlineData(918, 987)]
    [InlineData(162, 1301)]
    [InlineData(666, 673)]
    public void TheDropFollowsAPageThatShrank(int x, int y)
    {
        var (newX, newY) = DragShift.Follow(Before, After(), 162, 1615, x, y, 1080, 2400);
        var (wantedX, wantedY) = Shrunk(x, y);
        Assert.InRange(newX, wantedX - 12, wantedX + 12);
        Assert.InRange(newY, wantedY - 12, wantedY + 12);
    }

    [Fact]
    public void AStillPageKeepsTheDropWhereItWasAsked() =>
        Assert.Equal((918, 987), DragShift.Follow(Before, Before, 162, 1615, 918, 987, 1080, 2400));

    [Fact]
    public void TooFewWordsOrWordsThatDisagreeChangeNothing()
    {
        Assert.Equal((918, 987), DragShift.Follow([], After(), 162, 1615, 918, 987, 1080, 2400));
        Assert.Equal((918, 987), DragShift.Follow(Before[..2], After(), 162, 1615, 918, 987, 1080, 2400));
        // A list whose rows changed places while the item was held.
        List<OcrLine> mixed = [Word("Trains", 900, 1700), Word("Slides", 100, 300), Word("Movies", 500, 2000), Word("Notes", 200, 600)];
        Assert.Equal((918, 987), DragShift.Follow(Before, mixed, 162, 1615, 918, 987, 1080, 2400));
    }

    [Fact]
    public void ATargetInTheDockThatDidNotMoveIsNotShifted() =>
        Assert.Equal((666, 1970), DragShift.Follow(Before, After(), 162, 1615, 666, 1970, 1080, 2400));

    [Fact]
    public void AnEdgeColumnWithoutAReadLabelStillFollows()
    {
        var known = Before.Where(l => l.Text is not ("Movies" or "Notes")).ToList();
        Assert.InRange(DragShift.Follow(known, After(), 162, 1615, 918, 987, 1080, 2400).X, 830, 854);
    }

    [Fact]
    public void TheTopRowOfALandscapeHomeScreenFollows()
    {
        List<OcrLine> before = [Word("Trains", 300, 384), Word("Slides", 1200, 384), Word("Movies", 2000, 384), Word("Notes", 300, 700), Word("Music", 1200, 700)];
        var after = before.Select(l => Word(l.Text, 1200 + ((l.Left + l.Right) / 2 - 1200) * 0.8, 540 + ((l.Top + l.Bottom) / 2 - 540) * 0.8)).ToList();
        Assert.InRange(DragShift.Follow(before, after, 300, 610, 2000, 287, 2400, 1080).X, 1828, 1852);
    }
}
