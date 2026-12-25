namespace SpaceBattle.Lib
{
    public sealed class GameRulesTextBuilder
    {
        private static readonly IReadOnlyList<IRuleClauseParser> Parsers = RuleClauseParserFactory.CreateParsers();

        public string Translate(string rulesText, string version = "1.0.0")
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(rulesText);
            ArgumentException.ThrowIfNullOrWhiteSpace(version);

            var draft = new GameRulesTextDraftBuilder();
            foreach (var line in rulesText.Split('\n').Select(raw => raw.Trim()).Where(line => line.Length > 0))
            {
                Parsers.First(parser => parser.Matches(line)).Apply(line, draft);
            }

            return draft.BuildJson(version);
        }
    }
}
