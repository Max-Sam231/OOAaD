namespace SpaceBattle.Lib
{
    internal sealed class EntitiesClauseParser : IRuleClauseParser
    {
        private const string Prefix = "В игре есть ";

        public bool Matches(string line)
        {
            return line.StartsWith(Prefix, StringComparison.Ordinal);
        }

        public void Apply(string line, GameRulesTextDraftBuilder draft)
        {
            foreach (var entity in GameRulesTextDraftBuilder.ParseList(line.Substring(Prefix.Length)))
            {
                draft.AddEntity(entity);
            }
        }
    }
}
