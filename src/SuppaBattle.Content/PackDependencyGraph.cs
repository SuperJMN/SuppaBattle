using System.Diagnostics.CodeAnalysis;
using SuppaBattle.Presentation;

namespace SuppaBattle.Content;

internal static class PackDependencyGraph
{
    public static ContentPackDefinition[] OrderTopologically(IReadOnlyList<ContentPackDefinition> packs)
    {
        ArgumentNullException.ThrowIfNull(packs);
        ValidateNonNullElements(packs);

        if (!TryOrderIndices(packs, out var order))
        {
            ThrowCycleException(packs);
        }

        return order.Select(index => packs[index]).ToArray();
    }

    /// <summary>
    /// Computes the composition order as indices into <paramref name="packs"/>: dependencies (by case-insensitive id,
    /// including present optional dependencies) come first, and ties among ready packs break by canonical pack id
    /// (<c>OrdinalIgnoreCase</c>, then <c>Ordinal</c>, then input index). Returns <see langword="false"/> with an empty
    /// order when the packs contain a dependency cycle (including a pack depending on its own id).
    /// </summary>
    public static bool TryOrderIndices(IReadOnlyList<ContentPackDefinition> packs, out int[] order)
    {
        if (packs.Count == 0)
        {
            order = [];
            return true;
        }

        var indicesById = BuildIndicesById(packs);
        var dependents = new List<int>[packs.Count];
        var inDegree = new int[packs.Count];
        var seenEdges = new HashSet<(int DependencyIndex, int DependentIndex)>();

        for (var i = 0; i < packs.Count; i++)
        {
            dependents[i] = [];
        }

        for (var packIndex = 0; packIndex < packs.Count; packIndex++)
        {
            var pack = packs[packIndex];
            foreach (var dependency in pack.Dependencies)
            {
                if (!indicesById.TryGetValue(dependency.Id, out var dependencyIndices))
                {
                    continue;
                }

                foreach (var dependencyIndex in dependencyIndices)
                {
                    if (dependencyIndex == packIndex)
                    {
                        order = [];
                        return false;
                    }

                    if (seenEdges.Add((dependencyIndex, packIndex)))
                    {
                        dependents[dependencyIndex].Add(packIndex);
                        inDegree[packIndex]++;
                    }
                }
            }
        }

        var ready = new PriorityQueue<int, (string Id, int Index)>(PackPriorityComparer.Instance);
        for (var i = 0; i < packs.Count; i++)
        {
            if (inDegree[i] == 0)
            {
                ready.Enqueue(i, (packs[i].Id, i));
            }
        }

        var ordered = new List<int>(packs.Count);
        while (ready.Count > 0)
        {
            var current = ready.Dequeue();
            ordered.Add(current);

            foreach (var dependent in dependents[current])
            {
                inDegree[dependent]--;
                if (inDegree[dependent] == 0)
                {
                    ready.Enqueue(dependent, (packs[dependent].Id, dependent));
                }
            }
        }

        if (ordered.Count < packs.Count)
        {
            order = [];
            return false;
        }

        order = ordered.ToArray();
        return true;
    }

    public static IReadOnlyList<IReadOnlyList<string>> FindCycles(IReadOnlyList<ContentPackDefinition> packs)
    {
        ArgumentNullException.ThrowIfNull(packs);
        ValidateNonNullElements(packs);

        if (packs.Count == 0)
        {
            return [];
        }

        var canonicalIds = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var pack in packs)
        {
            if (!canonicalIds.TryGetValue(pack.Id, out var existing) ||
                CompareIds(pack.Id, existing) < 0)
            {
                canonicalIds[pack.Id] = pack.Id;
            }
        }

        var adjacency = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var id in canonicalIds.Values)
        {
            adjacency[id] = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        }

        foreach (var pack in packs)
        {
            var sourceId = canonicalIds[pack.Id];
            foreach (var dependency in pack.Dependencies)
            {
                if (canonicalIds.TryGetValue(dependency.Id, out var targetId))
                {
                    adjacency[sourceId].Add(targetId);
                }
            }
        }

        var sortedNodes = canonicalIds.Values
            .OrderBy(id => id, StringComparer.OrdinalIgnoreCase)
            .ThenBy(id => id, StringComparer.Ordinal)
            .ToArray();

        var sortedAdjacency = sortedNodes.ToDictionary(
            id => id,
            id => adjacency[id]
                .OrderBy(target => target, StringComparer.OrdinalIgnoreCase)
                .ThenBy(target => target, StringComparer.Ordinal)
                .ToArray(),
            StringComparer.OrdinalIgnoreCase);

        // 0 = unvisited, 1 = visiting, 2 = visited
        var state = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var stack = new List<string>();
        var stackIndex = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var reportedKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var cycles = new List<IReadOnlyList<string>>();

        void Visit(string node)
        {
            state[node] = 1;
            stackIndex[node] = stack.Count;
            stack.Add(node);

            foreach (var dependency in sortedAdjacency[node])
            {
                var nextState = state.GetValueOrDefault(dependency, 0);
                if (nextState == 1)
                {
                    var start = stackIndex[dependency];
                    var rawCycle = stack.Skip(start).ToArray();
                    var canonicalCycle = RotateToCanonicalStart(rawCycle);
                    var key = string.Join('\0', canonicalCycle);
                    if (reportedKeys.Add(key))
                    {
                        var closedCycle = new string[canonicalCycle.Length + 1];
                        Array.Copy(canonicalCycle, closedCycle, canonicalCycle.Length);
                        closedCycle[canonicalCycle.Length] = canonicalCycle[0];
                        cycles.Add(closedCycle);
                    }
                }
                else if (nextState == 0)
                {
                    Visit(dependency);
                }
            }

            stack.RemoveAt(stack.Count - 1);
            stackIndex.Remove(node);
            state[node] = 2;
        }

        foreach (var node in sortedNodes)
        {
            if (state.GetValueOrDefault(node, 0) == 0)
            {
                Visit(node);
            }
        }

        return cycles;
    }

    public static HashSet<int>[] BuildAncestors(IReadOnlyList<ContentPackDefinition> packs)
    {
        ArgumentNullException.ThrowIfNull(packs);
        ValidateNonNullElements(packs);

        var indicesById = BuildIndicesById(packs);
        var directDependencies = new HashSet<int>[packs.Count];
        for (var i = 0; i < packs.Count; i++)
        {
            directDependencies[i] = [];
            foreach (var dependency in packs[i].Dependencies)
            {
                if (!indicesById.TryGetValue(dependency.Id, out var depIndices))
                {
                    continue;
                }

                foreach (var depIndex in depIndices)
                {
                    if (depIndex != i)
                    {
                        directDependencies[i].Add(depIndex);
                    }
                }
            }
        }

        var ancestors = new HashSet<int>[packs.Count];
        for (var i = 0; i < packs.Count; i++)
        {
            var visited = new HashSet<int>();
            var queue = new Queue<int>();
            foreach (var dep in directDependencies[i])
            {
                if (visited.Add(dep))
                {
                    queue.Enqueue(dep);
                }
            }

            while (queue.Count > 0)
            {
                var current = queue.Dequeue();
                foreach (var next in directDependencies[current])
                {
                    if (next != i && visited.Add(next))
                    {
                        queue.Enqueue(next);
                    }
                }
            }

            ancestors[i] = visited;
        }

        return ancestors;
    }

    public static ContentPackValidationIssue CreateCycleIssue(IReadOnlyList<string> cycle)
    {
        var path = $"dependencies.{cycle[0]}";
        var formattedCycle = string.Join(" -> ", cycle.Select(id => $"'{id}'"));
        return new ContentPackValidationIssue(
            ContentPackValidationSeverity.Error,
            "dependency-cycle",
            path,
            $"Pack dependency cycle detected: {formattedCycle}.");
    }

    internal static void ValidateNonNullElements(IReadOnlyList<ContentPackDefinition> packs)
    {
        for (var i = 0; i < packs.Count; i++)
        {
            if (packs[i] is null)
            {
                throw new ArgumentNullException(nameof(packs), $"Pack at index {i} cannot be null.");
            }
        }
    }

    private static Dictionary<string, List<int>> BuildIndicesById(IReadOnlyList<ContentPackDefinition> packs)
    {
        var indicesById = new Dictionary<string, List<int>>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < packs.Count; i++)
        {
            var id = packs[i].Id;
            if (!indicesById.TryGetValue(id, out var list))
            {
                list = [];
                indicesById[id] = list;
            }

            list.Add(i);
        }

        return indicesById;
    }

    [DoesNotReturn]
    internal static void ThrowCycleException(IReadOnlyList<ContentPackDefinition> packs)
    {
        var issues = FindCycles(packs).Select(CreateCycleIssue).ToArray();
        throw new ContentValidationException(string.Join(Environment.NewLine, issues.Select(x => x.ToString())));
    }

    private static string[] RotateToCanonicalStart(string[] cycle)
    {
        var bestIndex = 0;
        for (var i = 1; i < cycle.Length; i++)
        {
            if (CompareIds(cycle[i], cycle[bestIndex]) < 0)
            {
                bestIndex = i;
            }
        }

        if (bestIndex == 0)
        {
            return cycle;
        }

        var rotated = new string[cycle.Length];
        for (var i = 0; i < cycle.Length; i++)
        {
            rotated[i] = cycle[(bestIndex + i) % cycle.Length];
        }

        return rotated;
    }

    private static int CompareIds(string left, string right)
    {
        var comparison = StringComparer.OrdinalIgnoreCase.Compare(left, right);
        return comparison != 0 ? comparison : StringComparer.Ordinal.Compare(left, right);
    }

    private sealed class PackPriorityComparer : IComparer<(string Id, int Index)>
    {
        public static PackPriorityComparer Instance { get; } = new();

        public int Compare((string Id, int Index) x, (string Id, int Index) y)
        {
            var idComparison = CompareIds(x.Id, y.Id);
            return idComparison != 0 ? idComparison : x.Index.CompareTo(y.Index);
        }
    }
}
