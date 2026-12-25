namespace SpaceBattle.Lib
{
    internal interface IRuleClauseParser
    {
        bool Matches(string line);

        void Apply(string line, GameRulesTextDraftBuilder draft);
    }
}
