using System.Text.Json;

namespace SpaceBattle.Lib
{
    internal sealed class GameRulesTextDraftBuilder
    {
        private readonly Dictionary<string, Dictionary<string, object>> _templates =
            new Dictionary<string, Dictionary<string, object>>(StringComparer.Ordinal);
        private readonly Dictionary<string, List<string>> _allowedByEntity =
            new Dictionary<string, List<string>>(StringComparer.Ordinal);
        private readonly Dictionary<string, ActionDraft> _actions =
            new Dictionary<string, ActionDraft>(StringComparer.Ordinal);
        private readonly List<(string NormA, string NormB, string Line)> _orderConstraints =
            new List<(string NormA, string NormB, string Line)>();

        public bool ContainsEntity(string entityName)
        {
            return _templates.ContainsKey(entityName);
        }

        public void AddEntity(string entityName)
        {
            _templates.TryAdd(entityName, new Dictionary<string, object>(StringComparer.Ordinal));
            _allowedByEntity.TryAdd(entityName, new List<string>());
        }

        public void AddEntityAction(string entityName, string actionName)
        {
            var entityActions = _allowedByEntity[entityName];
            RuleGuards.RunWhen(
                !entityActions.Contains(actionName, StringComparer.Ordinal),
                () => entityActions.Add(actionName));

            _actions.TryAdd(
                actionName,
                new ActionDraft(new List<string> { NormalizeStep(actionName) }));
        }

        public void SetExplicitActionSteps(string actionName, List<string> normalizedSteps)
        {
            RuleGuards.ThrowWhen(
                _actions.TryGetValue(actionName, out var existing) && existing.HasExplicitSteps,
                () => new ArgumentException($"Duplicate action '{actionName}'.", "rulesText"));

            _actions[actionName] = new ActionDraft(normalizedSteps) { HasExplicitSteps = true };
        }

        public void AddOrderConstraint(string firstStep, string secondStep, string line)
        {
            _orderConstraints.Add((NormalizeStep(firstStep), NormalizeStep(secondStep), line));
        }

        public string BuildJson(string version)
        {
            foreach (var entry in _allowedByEntity.Where(pair => pair.Value.Count > 0))
            {
                _templates[entry.Key]["AllowedActions"] = new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["type"] = "System.String",
                    ["value"] = string.Join(",", entry.Value)
                };
            }

            foreach (var item in _orderConstraints)
            {
                var constraint = $"{item.NormA} before {item.NormB}";
                var matchedActions = _actions.Values
                    .Where(action => action.Steps.Contains(item.NormA) && action.Steps.Contains(item.NormB))
                    .ToList();

                RuleGuards.ThrowWhen(
                    matchedActions.Count == 0,
                    () => new ArgumentException($"Order constraint '{item.Line}' does not match any action.", "rulesText"));

                foreach (var action in matchedActions)
                {
                    action.Order.Add(constraint);
                }
            }

            var serializedActions = new Dictionary<string, object>(_actions.Count, StringComparer.Ordinal);
            foreach (var entry in _actions)
            {
                serializedActions[entry.Key] = new Dictionary<string, object>(StringComparer.Ordinal)
                {
                    ["steps"] = entry.Value.Steps,
                    ["order"] = entry.Value.Order
                };
            }

            var payload = new Dictionary<string, object>(StringComparer.Ordinal)
            {
                ["version"] = version,
                ["templates"] = _templates,
                ["entities"] = Array.Empty<object>(),
                ["actions"] = serializedActions
            };

            return JsonSerializer.Serialize(payload);
        }

        public static bool MatchesSeparator(string line, string separator)
        {
            return line.Split(separator, StringSplitOptions.None).Length == 2;
        }

        public static (string Left, string Right) SplitTwo(string line, string separator)
        {
            var parts = line.Split(separator, StringSplitOptions.None);
            return (parts[0].Trim(), parts[1].Trim());
        }

        public static List<string> ParseList(string rawList)
        {
            var parts = rawList.Split(',');
            var result = new List<string>(parts.Length);
            foreach (var part in parts)
            {
                var item = part.Trim();
                RuleGuards.ThrowWhen(
                    item.Length == 0,
                    () => new ArgumentException($"Empty list element in '{rawList}'."));
                result.Add(item);
            }

            return result;
        }

        public static string NormalizeStep(string step)
        {
            return step.Contains('.', StringComparison.Ordinal) ? step : "Commands." + step;
        }

        private sealed class ActionDraft
        {
            public List<string> Steps { get; }
            public List<string> Order { get; } = new List<string>();
            public bool HasExplicitSteps { get; set; }

            public ActionDraft(List<string> steps)
            {
                Steps = steps;
            }
        }
    }
}
