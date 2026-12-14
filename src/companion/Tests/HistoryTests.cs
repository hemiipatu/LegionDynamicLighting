using LegionLightingProfiles.Core;
using Xunit;

namespace LegionLightingProfiles.Tests;

public class HistoryTests
{
    private static readonly Rgb Red = new(255, 0, 0), Blue = new(0, 0, 255), White = new(255, 255, 255);

    private static ProfileHistory New() => new(new ProfileDocument { Name = "Test" });

    [Fact]
    public void ADragIsOneStep()
    {
        var h = New();
        foreach (var key in new[] { "W", "A", "S" })
            h.Document.Paint(key, Red);
        Assert.True(h.Commit("Paint 3 keys"));

        Assert.Equal("Paint 3 keys", h.UndoStep);
        Assert.Equal("Paint 3 keys", h.Undo());
        Assert.Empty(h.Document.KeyColours);
        Assert.Null(h.UndoStep);

        Assert.Equal("Paint 3 keys", h.Redo());
        Assert.Equal(Red, h.Document.ColourOf("S"));
        Assert.Null(h.RedoStep);
    }

    [Fact]
    public void NothingChangedIsNotAStep()
    {
        var h = New();
        h.Document.Paint("W", h.Document.Base);
        Assert.False(h.Commit("Paint W"));
        Assert.Null(h.UndoStep);
        Assert.Null(h.Undo());
        Assert.Null(h.Redo());
    }

    [Fact]
    public void ANewStepForgetsRedo()
    {
        var h = New();
        h.Document.Paint("W", Red);
        h.Commit("Paint W");
        h.Undo();
        h.Document.Paint("A", Blue);
        h.Commit("Paint A");
        Assert.Null(h.RedoStep);
        Assert.Equal(h.Document.Base, h.Document.ColourOf("W"));
        Assert.Equal(Blue, h.Document.ColourOf("A"));
    }

    [Fact]
    public void EditingAfterUndoLeavesEarlierStatesAlone()
    {
        var h = New();
        h.Document.CreateGroup("Movement", ["W", "A"]);
        h.Document.Groups[0].Colour = Red;
        h.Commit("New group");
        h.Document.Groups[0].Colour = Blue;
        h.Document.Groups[0].Keys.Remove("A");
        h.Commit("Change group");
        h.Undo();
        h.Document.Groups[0].Colour = White; // not committed
        h.Redo();
        h.Undo();
        Assert.Equal(Red, h.Document.Groups[0].Colour);
        Assert.Equal(["W", "A"], h.Document.Groups[0].Keys);
    }

    [Fact]
    public void ChangedFollowsTheSavedState()
    {
        var h = New();
        Assert.False(h.IsChanged);
        h.Document.Paint("W", Red);
        h.Commit("Paint W");
        Assert.True(h.IsChanged);
        h.Undo();
        Assert.False(h.IsChanged);
        h.Redo();
        h.MarkSaved();
        Assert.False(h.IsChanged);
        h.Undo();
        Assert.True(h.IsChanged); // the file has the painted key, this does not
    }

    [Fact]
    public void RevertCanBeUndone()
    {
        var h = New();
        h.Document.Paint("W", Red);
        h.Commit("Paint W");
        Assert.True(h.Revert("Revert"));
        Assert.False(h.IsChanged);
        Assert.Empty(h.Document.KeyColours);
        Assert.Equal("Revert", h.Undo());
        Assert.Equal(Red, h.Document.ColourOf("W"));
        h.Undo();
        Assert.False(h.Revert("Revert"));
    }

    [Fact]
    public void OldStepsAreDropped()
    {
        var h = New();
        for (var i = 1; i <= ProfileHistory.MaxSteps + 10; i++)
        {
            h.Document.Priority = i;
            h.Commit($"Priority {i}");
        }
        var undone = 0;
        while (h.Undo() is not null)
            undone++;
        Assert.Equal(ProfileHistory.MaxSteps, undone);
        Assert.Equal(10, h.Document.Priority);
    }

    [Fact]
    public void CloneKeepsEverything()
    {
        var file = new ProfileFile
        {
            Name = "Full", Games = ["a.exe"], Priority = 3, Brightness = 0.4, Base = "#010203", LightBar = "#FF0000",
            Keys =
            [
                new() { Colour = "#00FF00", Keys = ["Q", "Lamp:12"] },
                new() { Name = "Movement", Colour = "#FFFFFF", Keys = ["W", "A"] },
            ],
            Effects = [new() { Type = "wave", Keys = ["W"] }],
        };
        var doc = ProfileDocument.FromFile(file, "x");
        var copy = doc.Clone();
        Assert.Equal(doc.ToJson(), copy.ToJson());
        var before = doc.ToJson();
        copy.Groups[0].Keys.Clear();
        copy.Effects[0].Type = "solid";
        copy.Kept[0].Keys!.Clear();
        copy.Games.Add("b.exe");
        copy.Paint(LightingZone.LightBar, Blue);
        Assert.Equal(before, doc.ToJson());
    }

    [Fact]
    public void PaintingAWholeGroupRecoloursIt()
    {
        var doc = new ProfileDocument();
        doc.CreateGroup("Movement", ["W", "A"]);
        doc.CreateGroup("Skills", ["Q", "E"]);
        doc.Paint(["W", "A", "Q", "Z"], Red);
        Assert.Equal(Red, doc.Groups[0].Colour);
        Assert.Equal(["W", "A"], doc.Groups[0].Keys);
        Assert.Equal(["E"], doc.Groups[1].Keys); // Q was only part of this one, so it left
        Assert.Equal(Red, doc.ColourOf("Q"));
        Assert.Equal(Red, doc.ColourOf("Z"));
        Assert.Equal(doc.Base, doc.ColourOf("E"));
    }

    [Fact]
    public void ResetKeepsGroups()
    {
        var doc = new ProfileDocument { Base = Blue };
        doc.CreateGroup("Movement", ["W", "A"]);
        doc.Paint(["W", "A"], Red);
        doc.Paint("Q", White);
        doc.Paint(LightingZone.Logo, White);
        doc.ResetColours();
        Assert.Empty(doc.KeyColours);
        Assert.Empty(doc.Zones);
        Assert.Equal(Blue, doc.ColourOf("W"));
        Assert.Equal(["W", "A"], Assert.Single(doc.Groups).Keys);
    }
}
