namespace SpaceBattle.Lib
{
    internal sealed class BeforeClauseParser : IRuleClauseParser
    {
        private const string Separator = " до ";

        public bool Matches(string line)
        {
            return GameRulesTextDraftBuilder.MatchesSeparator(line, Separator);
        }

        public void Apply(string line, GameRulesTextDraftBuilder draft)
        {
            var (firstStep, secondStep) = GameRulesTextDraftBuilder.SplitTwo(line, Separator);
            draft.AddOrderConstraint(firstStep, secondStep, line);
        }
    }
}
