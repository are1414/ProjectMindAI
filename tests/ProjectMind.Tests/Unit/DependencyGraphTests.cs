using ProjectMind.Application.Dependencies;

namespace ProjectMind.Tests.Unit;

public class DependencyGraphTests
{
    // 1 → 2 → 3
    private static readonly (int, int)[] Chain = [(1, 2), (2, 3)];

    [Fact]
    public void Self_dependency_is_a_cycle() =>
        Assert.True(DependencyGraph.WouldCreateCycle([], 5, 5));

    [Fact]
    public void Closing_edge_back_to_start_creates_cycle() =>
        Assert.True(DependencyGraph.WouldCreateCycle(Chain, 3, 1));

    [Fact]
    public void Direct_reverse_edge_creates_cycle() =>
        Assert.True(DependencyGraph.WouldCreateCycle(Chain, 2, 1));

    [Fact]
    public void Forward_shortcut_is_not_a_cycle() =>
        Assert.False(DependencyGraph.WouldCreateCycle(Chain, 1, 3));

    [Fact]
    public void Edge_to_unrelated_node_is_not_a_cycle() =>
        Assert.False(DependencyGraph.WouldCreateCycle(Chain, 3, 4));

    // Geliştirme (1) → alt işleri Backend API (2) ve Arayüz (3); Test (4) üst seviyede.
    private static readonly Dictionary<int, int?> Tree = new() { [1] = null, [2] = 1, [3] = 1, [4] = null };

    [Fact]
    public void Parent_dependency_is_expanded_to_children_when_looking_for_cycles()
    {
        // Geliştirme → Test ve Test → Backend API: ham grafikte döngü yok (2'den çıkan kenar yok),
        // ama planlama açılımında Backend API → Test → Backend API döngüsü var (taramada bulunan hata).
        (int, int)[] edges = [(1, 4), (4, 2)];
        Assert.False(DependencyGraph.WouldCreateCycle([(1, 4)], 4, 2));
        Assert.True(DependencyGraph.HasCycleWhenExpanded(Tree, edges));
    }

    [Fact]
    public void Expanded_graph_without_cycle_is_accepted()
    {
        // Geliştirme → Test ve Arayüz → Backend API: açılımda 2 → 4, 3 → 4, 3 → 2; döngü yok.
        Assert.False(DependencyGraph.HasCycleWhenExpanded(Tree, [(1, 4), (3, 2)]));
        Assert.False(DependencyGraph.HasCycleWhenExpanded(Tree, []));
    }

    [Fact]
    public void Same_branch_detects_parent_and_descendants_only()
    {
        Assert.True(DependencyGraph.AreInSameBranch(Tree, 1, 2));
        Assert.True(DependencyGraph.AreInSameBranch(Tree, 3, 1));
        Assert.False(DependencyGraph.AreInSameBranch(Tree, 2, 3));   // kardeşler bağımlı olabilir
        Assert.False(DependencyGraph.AreInSameBranch(Tree, 1, 4));
    }

    [Fact]
    public void Diamond_shape_is_not_a_cycle()
    {
        // 1 → 2 → 4 ve 1 → 3; 3 → 4 eklemek döngü değildir.
        (int, int)[] edges = [(1, 2), (2, 4), (1, 3)];
        Assert.False(DependencyGraph.WouldCreateCycle(edges, 3, 4));
    }
}
