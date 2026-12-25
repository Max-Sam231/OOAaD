namespace SpaceBattle.Lib
{
    internal sealed class CanClauseParser : IRuleClauseParser
    {
        private const string Separator = " может ";

        public bool Matches(string line)
        {
            return GameRulesTextDraftBuilder.MatchesSeparator(line, Separator);
        }

        public void Apply(string line, GameRulesTextDraftBuilder draft)
        {
            var (entityName, actionsText) = GameRulesTextDraftBuilder.SplitTwo(line, Separator);
            RuleGuards.ThrowWhen(
                !draft.ContainsEntity(entityName),
                () => new ArgumentException($"Unknown entity '{entityName}'.", "rulesText"));

            foreach (var actionName in GameRulesTextDraftBuilder.ParseList(actionsText))
            {
                draft.AddEntityAction(entityName, actionName);
            }
        }
    }
}
