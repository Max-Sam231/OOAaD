namespace SpaceBattle.Lib
{
    internal sealed class UnrecognizedClauseParser : IRuleClauseParser
    {
        public bool Matches(string line)
        {
            return true;
        }

        public void Apply(string line, GameRulesTextDraftBuilder draft)
        {
            throw new ArgumentException($"Unrecognized rule line '{line}'.", "rulesText");
        }
    }
}
