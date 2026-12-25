namespace SpaceBattle.Lib
{
    internal static class RuleClauseParserFactory
    {
        public static IReadOnlyList<IRuleClauseParser> CreateParsers()
        {
            return new IRuleClauseParser[]
            {
                new EntitiesClauseParser(),
                new CanClauseParser(),
                new IncludesClauseParser(),
                new BeforeClauseParser(),
                new UnrecognizedClauseParser(),
            };
        }
    }
}
