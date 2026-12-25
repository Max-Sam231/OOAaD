using System.Text.Json;

namespace SpaceBattle.Lib
{
    public sealed class GameRulesParserBuilder
    {
        private readonly TopologicalOrderBuilder _sorter;

        public GameRulesParserBuilder(TopologicalOrderBuilder sorter)
        {
            ArgumentNullException.ThrowIfNull(sorter);
            _sorter = sorter;
        }

        public GameRulesConfig Parse(string json)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(json);

            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;

            JsonRuleValidators.RequireKind(
                root,
                JsonValueKind.Object,
                () => "Game rules JSON root must be an object.",
                nameof(json));

            var versionElement = JsonRuleValidators.RequireProperty(
                root,
                "version",
                () => "Game rules JSON must define a non-empty string 'version'.");
            var version = JsonRuleValidators.RequireNonEmptyString(
                versionElement,
                () => "Game rules JSON must define a non-empty string 'version'.");

            var victoryTarget = ReadVictoryTarget(root);
            var templates = ReadTemplates(root);
            var collisions = ReadCollisions(root);
            var entities = ReadEntities(root);
            var actions = ReadActions(root);

            return new GameRulesConfig(version, json, entities, actions, victoryTarget, templates, collisions);
        }

        private static string? ReadVictoryTarget(JsonElement root)
        {
            return JsonRuleValidators.ReadOptional<string?>(
                root,
                "victory_target",
                () => null,
                element => JsonRuleValidators.RequireNonEmptyString(
                    element,
                    () => "Optional 'victory_target' must be a non-empty string."));
        }

        private static Dictionary<string, IReadOnlyDictionary<string, Dictionary<string, JsonElement>>> ReadTemplates(JsonElement root)
        {
            return JsonRuleValidators.ReadOptional(
                root,
                "templates",
                () => new Dictionary<string, IReadOnlyDictionary<string, Dictionary<string, JsonElement>>>(StringComparer.Ordinal),
                ReadTemplatesObject);
        }

        private static Dictionary<string, IReadOnlyDictionary<string, Dictionary<string, JsonElement>>> ReadTemplatesObject(
            JsonElement templatesElement)
        {
            JsonRuleValidators.RequireKind(
                templatesElement,
                JsonValueKind.Object,
                () => "Optional 'templates' must be a JSON object.");

            var templates = new Dictionary<string, IReadOnlyDictionary<string, Dictionary<string, JsonElement>>>(StringComparer.Ordinal);
            foreach (var templateProp in templatesElement.EnumerateObject())
            {
                RuleGuards.ThrowWhen(
                    string.IsNullOrWhiteSpace(templateProp.Name),
                    () => new ArgumentException("Template name must not be empty or whitespace."));

                var props = ReadPropertyMap(templateProp.Value, $"template '{templateProp.Name}'");
                RuleGuards.ThrowWhen(
                    !templates.TryAdd(templateProp.Name, props),
                    () => new ArgumentException($"Duplicate template '{templateProp.Name}'."));
            }

            return templates;
        }

        private static Dictionary<string, string> ReadCollisions(JsonElement root)
        {
            return JsonRuleValidators.ReadOptional(
                root,
                "collisions",
                () => new Dictionary<string, string>(StringComparer.Ordinal),
                ReadCollisionsObject);
        }

        private static Dictionary<string, string> ReadCollisionsObject(JsonElement collisionsElement)
        {
            JsonRuleValidators.RequireKind(
                collisionsElement,
                JsonValueKind.Object,
                () => "Optional 'collisions' must be a JSON object.");

            var collisions = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var pairProp in collisionsElement.EnumerateObject())
            {
                var parts = pairProp.Name.Split('.');
                RuleGuards.ThrowWhen(
                    parts.Length != 2
                        || string.IsNullOrWhiteSpace(parts[0])
                        || string.IsNullOrWhiteSpace(parts[1]),
                    () => new ArgumentException($"Invalid collision pair key '{pairProp.Name}'. Expected '<A>.<B>'."));

                var handler = JsonRuleValidators.RequireNonEmptyString(
                    pairProp.Value,
                    () => $"Collision handler for '{pairProp.Name}' must be a non-empty string.");

                var normalizedKey = string.CompareOrdinal(parts[0], parts[1]) <= 0
                    ? $"{parts[0]}.{parts[1]}"
                    : $"{parts[1]}.{parts[0]}";

                RuleGuards.ThrowWhen(
                    !collisions.TryAdd(normalizedKey, handler),
                    () => new ArgumentException($"Duplicate collision pair '{normalizedKey}'."));
            }

            return collisions;
        }

        private static List<GameRuleEntity> ReadEntities(JsonElement root)
        {
            var entitiesElement = JsonRuleValidators.RequirePropertyOfKind(
                root,
                "entities",
                JsonValueKind.Array,
                () => "Game rules JSON must define an array 'entities'.");

            var entities = new List<GameRuleEntity>();
            var seenEntityIds = new HashSet<int>();

            foreach (var entityElement in entitiesElement.EnumerateArray())
            {
                JsonRuleValidators.RequireKind(
                    entityElement,
                    JsonValueKind.Object,
                    () => "Each entry in 'entities' must be a JSON object.");

                var idElement = JsonRuleValidators.RequireProperty(
                    entityElement,
                    "id",
                    () => "Each entity must define an Int32 'id'.");
                var id = JsonRuleValidators.RequireInt32(
                    idElement,
                    () => "Each entity must define an Int32 'id'.");

                RuleGuards.ThrowWhen(
                    !seenEntityIds.Add(id),
                    () => new ArgumentException($"Duplicate entity id '{id}'."));

                var propertiesElement = JsonRuleValidators.RequireProperty(
                    entityElement,
                    "properties",
                    () => $"Entity '{id}' must define 'properties'.");

                var properties = ReadPropertyMap(propertiesElement, $"entity '{id}' properties");
                entities.Add(new GameRuleEntity(id, properties));
            }

            return entities;
        }

        private List<GameRuleAction> ReadActions(JsonElement root)
        {
            var actionsElement = JsonRuleValidators.RequirePropertyOfKind(
                root,
                "actions",
                JsonValueKind.Object,
                () => "Game rules JSON must define an object 'actions'.");

            var actions = new List<GameRuleAction>();
            var actionNames = new List<string>();
            var actionNameSet = new HashSet<string>(StringComparer.Ordinal);

            foreach (var actionProp in actionsElement.EnumerateObject())
            {
                var actionName = actionProp.Name;
                RuleGuards.ThrowWhen(
                    string.IsNullOrWhiteSpace(actionName),
                    () => new ArgumentException("Action name must not be empty or whitespace."));

                RuleGuards.ThrowWhen(
                    !actionNameSet.Add(actionName),
                    () => new ArgumentException($"Duplicate action '{actionName}'."));

                var actionBody = actionProp.Value;
                JsonRuleValidators.RequireKind(
                    actionBody,
                    JsonValueKind.Object,
                    () => $"Action '{actionName}' must be a JSON object.");

                var stepsElement = JsonRuleValidators.RequirePropertyOfKind(
                    actionBody,
                    "steps",
                    JsonValueKind.Array,
                    () => $"Action '{actionName}' must define an array 'steps'.");

                var steps = JsonRuleValidators.RequireStringArray(
                    stepsElement,
                    () => $"Action '{actionName}' contains a non-string or empty step.");

                RuleGuards.ThrowWhen(
                    steps.Count == 0,
                    () => new ArgumentException($"Action '{actionName}' must contain at least one step."));

                var orderConstraints = JsonRuleValidators.ReadOptional(
                    actionBody,
                    "order",
                    () => new List<string>(),
                    orderElement => ReadOrderConstraints(orderElement, actionName));

                var orderedSteps = _sorter.SortActionSteps(actionName, steps, orderConstraints);
                actions.Add(new GameRuleAction(actionName, orderedSteps));
                actionNames.Add(actionName);
            }

            RuleGuards.RunWhen(
                actionNames.Count > 0,
                () => _sorter.Sort("actions", actionNames, CollectCrossActionEdges(actions, actionNameSet)));

            return actions;
        }

        private static List<string> ReadOrderConstraints(JsonElement orderElement, string actionName)
        {
            JsonRuleValidators.RequireKind(
                orderElement,
                JsonValueKind.Array,
                () => $"Action '{actionName}' field 'order' must be an array.");

            return JsonRuleValidators.RequireStringArray(
                orderElement,
                () => $"Action '{actionName}' contains a non-string or empty order constraint.");
        }

        private static List<(string From, string To)> CollectCrossActionEdges(
            IEnumerable<GameRuleAction> actions,
            HashSet<string> actionNameSet)
        {
            return actions
                .SelectMany(action => action.OrderedSteps
                    .Where(step => step.StartsWith("Macro.", StringComparison.Ordinal))
                    .Select(step => step.Substring("Macro.".Length))
                    .Where(actionNameSet.Contains)
                    .Select(target => (action.Name, target)))
                .ToList();
        }

        private static Dictionary<string, Dictionary<string, JsonElement>> ReadPropertyMap(
            JsonElement propertiesElement,
            string context)
        {
            JsonRuleValidators.RequireKind(
                propertiesElement,
                JsonValueKind.Object,
                () => $"{context} must be a JSON object.");

            var result = new Dictionary<string, Dictionary<string, JsonElement>>(StringComparer.Ordinal);
            foreach (var property in propertiesElement.EnumerateObject())
            {
                JsonRuleValidators.RequireKind(
                    property.Value,
                    JsonValueKind.Object,
                    () => $"Property '{property.Name}' in {context} must be a JSON object.");

                var fields = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
                foreach (var field in property.Value.EnumerateObject())
                {
                    fields[field.Name] = field.Value.Clone();
                }

                result[property.Name] = fields;
            }

            return result;
        }
    }
}
