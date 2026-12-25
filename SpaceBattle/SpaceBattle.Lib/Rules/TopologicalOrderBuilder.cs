namespace SpaceBattle.Lib
{
    public sealed class TopologicalOrderBuilder
    {
        public IReadOnlyList<string> Sort(
            string graphName,
            IReadOnlyList<string> nodes,
            IReadOnlyList<(string From, string To)> edges)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(graphName);
            ArgumentNullException.ThrowIfNull(nodes);
            ArgumentNullException.ThrowIfNull(edges);

            RuleGuards.ThrowWhen(
                nodes.Count == 0,
                () => new ArgumentException($"Graph '{graphName}' must contain at least one node.", nameof(nodes)));

            var indexByName = BuildNodeIndex(graphName, nodes);
            var (adjacency, inDegree) = BuildGraph(graphName, nodes.Count, indexByName, edges);
            var ready = new SortedSet<int>(
                Enumerable.Range(0, nodes.Count).Where(index => inDegree[index] == 0));

            var ordered = new List<string>(nodes.Count);
            while (ready.Count > 0)
            {
                var current = ready.Min;
                ready.Remove(current);
                ordered.Add(nodes[current]);

                foreach (var next in adjacency[current])
                {
                    inDegree[next]--;
                    RuleGuards.RunWhen(inDegree[next] == 0, () => ready.Add(next));
                }
            }

            RuleGuards.ThrowWhen(
                ordered.Count != nodes.Count,
                () => new InvalidOperationException(
                    $"Cycle detected in graph '{graphName}' involving: {string.Join(", ", nodes.Where((_, index) => inDegree[index] > 0))}."));

            return ordered;
        }

        public IReadOnlyList<string> SortActionSteps(
            string actionName,
            IReadOnlyList<string> steps,
            IReadOnlyList<string> orderConstraints)
        {
            ArgumentNullException.ThrowIfNull(orderConstraints);

            var parsedEdges = new List<(string From, string To)>(orderConstraints.Count);
            foreach (var constraint in orderConstraints)
            {
                ArgumentException.ThrowIfNullOrWhiteSpace(constraint);

                var parts = constraint.Split(" before ", StringSplitOptions.None);
                RuleGuards.ThrowWhen(
                    parts.Length != 2,
                    () => new ArgumentException(
                        $"Invalid order constraint '{constraint}' in action '{actionName}'. Expected '<A> before <B>'.",
                        nameof(orderConstraints)));

                parsedEdges.Add((parts[0], parts[1]));
            }

            return Sort(actionName, steps, parsedEdges);
        }

        private static Dictionary<string, int> BuildNodeIndex(string graphName, IReadOnlyList<string> nodes)
        {
            var indexByName = new Dictionary<string, int>(nodes.Count, StringComparer.Ordinal);
            for (var index = 0; index < nodes.Count; index++)
            {
                var node = nodes[index];
                ArgumentException.ThrowIfNullOrWhiteSpace(node);

                RuleGuards.ThrowWhen(
                    !indexByName.TryAdd(node, index),
                    () => new ArgumentException($"Duplicate node '{node}' in graph '{graphName}'.", nameof(nodes)));
            }

            return indexByName;
        }

        private static (List<int>[] Adjacency, int[] InDegree) BuildGraph(
            string graphName,
            int nodeCount,
            Dictionary<string, int> indexByName,
            IReadOnlyList<(string From, string To)> edges)
        {
            var adjacency = Enumerable.Range(0, nodeCount)
                .Select(_ => new List<int>())
                .ToArray();
            var inDegree = new int[nodeCount];
            var seenEdges = new HashSet<(int From, int To)>();

            foreach (var edge in edges)
            {
                ArgumentException.ThrowIfNullOrWhiteSpace(edge.From);
                ArgumentException.ThrowIfNullOrWhiteSpace(edge.To);

                var fromIndex = ResolveNodeIndex(indexByName, edge.From, graphName);
                var toIndex = ResolveNodeIndex(indexByName, edge.To, graphName);

                RuleGuards.ThrowWhen(
                    fromIndex == toIndex,
                    () => new InvalidOperationException($"Self-loop detected on '{edge.From}' in graph '{graphName}'."));

                RuleGuards.RunWhen(
                    seenEdges.Add((fromIndex, toIndex)),
                    () =>
                    {
                        adjacency[fromIndex].Add(toIndex);
                        inDegree[toIndex]++;
                    });
            }

            return (adjacency, inDegree);
        }

        private static int ResolveNodeIndex(
            Dictionary<string, int> indexByName,
            string nodeName,
            string graphName)
        {
            var found = indexByName.TryGetValue(nodeName, out var index);
            RuleGuards.ThrowWhen(
                !found,
                () => new ArgumentException($"Unknown node '{nodeName}' in graph '{graphName}'.", "edges"));
            return index;
        }
    }
}
