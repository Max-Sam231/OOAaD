namespace SpaceBattle.Lib
{
    internal sealed class IncludesClauseParser : IRuleClauseParser
    {
        private const string Separator = " включает ";

        public bool Matches(string line)
        {
            return GameRulesTextDraftBuilder.MatchesSeparator(line, Separator);
        }

        public void Apply(string line, GameRulesTextDraftBuilder draft)
        {
            var (actionName, stepsText) = GameRulesTextDraftBuilder.SplitTwo(line, Separator);
            var normalizedSteps = GameRulesTextDraftBuilder.ParseList(stepsText)
                .Select(GameRulesTextDraftBuilder.NormalizeStep)
                .ToList();

            draft.SetExplicitActionSteps(actionName, normalizedSteps);
        }
    }
}
