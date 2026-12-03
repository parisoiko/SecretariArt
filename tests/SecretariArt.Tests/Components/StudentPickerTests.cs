using AngleSharp.Dom;
using Bunit;
using Microsoft.AspNetCore.Components;
using SecretariArt.Client.Courses;

namespace SecretariArt.Tests.Components;

// "Add students" on a course's page (step 20, WebAssembly). The filter only hides names: every box stays in the form, so
// a student ticked and then filtered out is still posted.
public class StudentPickerTests : WebAssemblyIslandTest
{
    private static readonly List<StudentChoice> Students =
    [
        new("u-maria", "Maria Georgiou", null),
        new("u-yannis", "Γιάννης Νικολάου", "el"),
        new("u-ioanna", "Ioanna Petrou", null),
    ];

    private IRenderedComponent<StudentPicker> Render() => Render<StudentPicker>(p => p.Add(c => c.Students, Students));

    private static IElement Chip(IRenderedComponent<StudentPicker> cut, string id) =>
        cut.Find($"input[value='{id}']").ParentElement!;

    [Fact]
    public void Filtering_HidesNames_ButKeepsEveryBoxInTheForm()
    {
        IRenderedComponent<StudentPicker> cut = Render();

        cut.Find("input[type=search]").Input("γιαννης");

        Assert.False(Chip(cut, "u-yannis").HasAttribute("hidden"));
        Assert.True(Chip(cut, "u-maria").HasAttribute("hidden"));
        Assert.True(Chip(cut, "u-ioanna").HasAttribute("hidden"));
        // Hidden, not removed: each box is still there, named StudentIds, so a ticked one is still posted.
        Assert.Equal(["u-maria", "u-yannis", "u-ioanna"],
            cut.FindAll("input[type=checkbox][name=StudentIds]").Select(b => b.GetAttribute("value")));
    }

    [Fact]
    public void ClearingTheFilter_ShowsEveryoneAgain()
    {
        // Whether a hidden box stays ticked is the browser's own state, which bUnit can't hold: step20.mjs checks it.
        IRenderedComponent<StudentPicker> cut = Render();

        cut.Find("input[type=search]").Input("maria");
        cut.Find("input[type=search]").Input("");

        Assert.All(cut.FindAll("label.check-chip"), l => Assert.False(l.HasAttribute("hidden")));
    }

    [Fact]
    public void ServerRendered_ListsEveryone_WithoutTheFilter()
    {
        // Before .NET runs in the browser (or with JavaScript off) the box would filter nothing, and Enter in it would
        // post the form, so it isn't there (22d).
        SetRendererInfo(new RendererInfo("Static", isInteractive: false));
        IRenderedComponent<StudentPicker> cut = Render();

        Assert.Empty(cut.FindAll("input[type=search]"));
        Assert.Equal(3, cut.FindAll("label.check-chip").Count);
        Assert.All(cut.FindAll("label.check-chip"), l => Assert.False(l.HasAttribute("hidden")));
    }
}
