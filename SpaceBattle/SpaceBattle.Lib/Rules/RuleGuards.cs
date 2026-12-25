namespace SpaceBattle.Lib
{
    internal static class RuleGuards
    {
        private static readonly Dictionary<bool, Action<Func<Exception>>> ThrowDispatch =
            new Dictionary<bool, Action<Func<Exception>>>
            {
                [false] = _ => { },
                [true] = factory => throw factory(),
            };

        private static readonly Dictionary<bool, Action<Action>> RunDispatch =
            new Dictionary<bool, Action<Action>>
            {
                [false] = _ => { },
                [true] = action => action(),
            };

        public static void ThrowWhen(bool condition, Func<Exception> exceptionFactory)
        {
            ThrowDispatch[condition](exceptionFactory);
        }

        public static void RunWhen(bool condition, Action action)
        {
            RunDispatch[condition](action);
        }
    }
}
