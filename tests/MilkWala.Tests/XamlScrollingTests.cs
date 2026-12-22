using System.Xml.Linq;
using Xunit;

namespace MilkWala.Tests;

/// <summary>
/// Guards how the screens scroll. A list control inside a <c>ScrollView</c> or a stack is offered unlimited height:
/// it then builds every row at once and can be measured wrong, which shows up as clipped or stuck content
/// (issue #26). Put the page content in the list's Header/Footer, or use <c>BindableLayout</c> for a short list.
/// </summary>
public class XamlScrollingTests
{
    private static readonly HashSet<string> ScrollingLists = new() { "CollectionView", "ListView", "CarouselView" };
    private static readonly HashSet<string> UnboundedContainers = new() { "ScrollView", "VerticalStackLayout", "StackLayout" };

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "MilkWala.csproj")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Could not find the repository root (MilkWala.csproj).");
    }

    private static IEnumerable<string> ScreenFiles() =>
        new[] { "Views", "Controls" }.SelectMany(folder =>
            Directory.EnumerateFiles(Path.Combine(RepoRoot(), folder), "*.xaml", SearchOption.AllDirectories));

    [Fact]
    public void No_scrolling_list_is_nested_inside_a_scroll_view_a_stack_or_another_list()
    {
        var nested = new List<string>();
        int listsChecked = 0;

        foreach (var file in ScreenFiles())
        {
            foreach (var list in XDocument.Load(file).Descendants().Where(e => ScrollingLists.Contains(e.Name.LocalName)))
            {
                listsChecked++;
                var container = list.Ancestors().FirstOrDefault(a =>
                    UnboundedContainers.Contains(a.Name.LocalName) || ScrollingLists.Contains(a.Name.LocalName));
                if (container != null)
                    nested.Add($"{Path.GetFileName(file)}: {list.Name.LocalName} inside {container.Name.LocalName}");
            }
        }

        Assert.True(listsChecked > 0, "No list was found, so this check is not looking where the screens are.");
        Assert.True(nested.Count == 0, string.Join("\n", nested));
    }
}
