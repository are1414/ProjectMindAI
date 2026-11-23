using ProjectMind.Application.WorkItems;

namespace ProjectMind.Application.Dependencies;

/// <summary>Finish-to-Start bağımlılık grafiği üzerinde saf (veritabanından bağımsız) kontroller.</summary>
public static class DependencyGraph
{
    /// <summary>
    /// predecessor → successor kenarı eklenirse döngü oluşur mu?
    /// Döngü, successor'dan mevcut kenarlarla predecessor'a ulaşılabiliyorsa oluşur.
    /// </summary>
    public static bool WouldCreateCycle(
        IEnumerable<(int PredecessorId, int SuccessorId)> existingEdges, int predecessorId, int successorId)
    {
        if (predecessorId == successorId)
            return true;

        var adjacency = existingEdges
            .GroupBy(e => e.PredecessorId)
            .ToDictionary(g => g.Key, g => g.Select(e => e.SuccessorId).ToList());

        var visited = new HashSet<int>();
        var stack = new Stack<int>();
        stack.Push(successorId);

        while (stack.Count > 0)
        {
            var node = stack.Pop();
            if (node == predecessorId)
                return true;
            if (!visited.Add(node) || !adjacency.TryGetValue(node, out var next))
                continue;
            foreach (var n in next)
                stack.Push(n);
        }

        return false;
    }

    /// <summary>
    /// Bağımlılıklar alt işlere açıldığında döngü var mı? Planlama (ScheduleService) üst işin bağımlılığını alt işlerine
    /// (yapraklarına) uygular: "Geliştirme → Test" ise Geliştirme'nin her yaprağı Test'in her yaprağından önce biter.
    /// Ham grafikte döngü olmasa da bu açılımda döngü oluşabilir (ör. Geliştirme → Test ve Test → Geliştirme'nin bir
    /// alt işi); o zaman plan, durum ve what-if hesaplanamaz.
    /// </summary>
    public static bool HasCycleWhenExpanded(
        IReadOnlyDictionary<int, int?> parentOf, IEnumerable<(int PredecessorId, int SuccessorId)> edges)
    {
        var parents = parentOf.Values.OfType<int>().ToHashSet();
        var leavesCache = new Dictionary<int, List<int>>();
        List<int> LeavesOf(int id)
        {
            if (!leavesCache.TryGetValue(id, out var leaves))
                leavesCache[id] = leaves = WorkItemTree.SubtreeIds(parentOf, id).Where(i => !parents.Contains(i)).ToList();
            return leaves;
        }

        var successors = new Dictionary<int, HashSet<int>>();
        foreach (var (predecessor, successor) in edges)
            foreach (var p in LeavesOf(predecessor))
                foreach (var s in LeavesOf(successor))
                    if (p != s)
                    {
                        if (!successors.TryGetValue(p, out var next))
                            successors[p] = next = [];
                        next.Add(s);
                    }

        // Kahn: giriş derecesi sıfır olanlar sırayla çıkarılır; çıkarılamayan düğüm kalırsa döngü vardır.
        var nodes = successors.Keys.Concat(successors.Values.SelectMany(v => v)).ToHashSet();
        var inDegree = nodes.ToDictionary(n => n, _ => 0);
        foreach (var s in successors.Values.SelectMany(v => v))
            inDegree[s]++;
        var ready = new Queue<int>(inDegree.Where(kv => kv.Value == 0).Select(kv => kv.Key));
        var removed = 0;
        while (ready.Count > 0)
        {
            var node = ready.Dequeue();
            removed++;
            if (!successors.TryGetValue(node, out var next))
                continue;
            foreach (var s in next)
                if (--inDegree[s] == 0)
                    ready.Enqueue(s);
        }
        return removed < nodes.Count;
    }

    /// <summary>İki iş aynı dalda mı (biri diğerinin üst işi ya da alt işi)?</summary>
    public static bool AreInSameBranch(IReadOnlyDictionary<int, int?> parentOf, int a, int b) =>
        WorkItemTree.SubtreeIds(parentOf, a).Contains(b) || WorkItemTree.SubtreeIds(parentOf, b).Contains(a);
}
