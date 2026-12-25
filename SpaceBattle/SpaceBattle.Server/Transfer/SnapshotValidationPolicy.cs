namespace SpaceBattle.Server
{
    internal static class SnapshotValidationPolicy
    {
        private static readonly Dictionary<bool, Action<string>> InvalidOperationGuards =
            new Dictionary<bool, Action<string>>
            {
                [true] = static _ => { },
                [false] = static message => throw new InvalidOperationException(message),
            };

        public static void Ensure(bool condition, string message)
        {
            InvalidOperationGuards[condition](message);
        }
    }
}
