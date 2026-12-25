using System.Globalization;

namespace SpaceBattle.Lib
{
    public sealed class CollisionMatrixFactory
    {
        private const string ExpectedHeader = "dx,dy,ddx,ddy";

        private static readonly Dictionary<bool, Action> HeaderValidators =
            new Dictionary<bool, Action>
            {
                [false] = static () => throw new FormatException("Collision matrix CSV must start with header 'dx,dy,ddx,ddy'."),
                [true] = static () => { },
            };

        private static readonly Dictionary<bool, Action<int>> ColumnCountValidators =
            new Dictionary<bool, Action<int>>
            {
                [false] = static lineNumber => throw new FormatException($"Invalid column count at line {lineNumber}."),
                [true] = static _ => { },
            };

        private static readonly Dictionary<bool, Action<int>> IntegerValidators =
            new Dictionary<bool, Action<int>>
            {
                [false] = static lineNumber => throw new FormatException($"Invalid integer value at line {lineNumber}."),
                [true] = static _ => { },
            };

        private static readonly Dictionary<bool, Action<HashSet<(int Dx, int Dy, int Ddx, int Ddy)>, string, int>> LineProcessors =
            new Dictionary<bool, Action<HashSet<(int Dx, int Dy, int Ddx, int Ddy)>, string, int>>
            {
                [true] = static (_, _, _) => { },
                [false] = ProcessDataLine,
            };

        public static ICollisionMatrix Load(TextReader reader)
        {
            ArgumentNullException.ThrowIfNull(reader);

            var header = reader.ReadLine();
            HeaderValidators[header is not null && string.Equals(header.Trim(), ExpectedHeader, StringComparison.Ordinal)]();

            var entries = new HashSet<(int Dx, int Dy, int Ddx, int Ddy)>();
            var lineNumber = 1;

            while (reader.ReadLine() is { } line)
            {
                lineNumber++;
                LineProcessors[string.IsNullOrWhiteSpace(line)](entries, line, lineNumber);
            }

            return new CollisionMatrix(entries);
        }

        public static ICollisionMatrix LoadFromFile(string filePath)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(filePath);

            using var reader = new StreamReader(filePath);
            return Load(reader);
        }

        private static void ProcessDataLine(
            HashSet<(int Dx, int Dy, int Ddx, int Ddy)> entries,
            string line,
            int lineNumber)
        {
            var parts = line.Split(',');
            ColumnCountValidators[parts.Length == 4](lineNumber);

            var validInts = int.TryParse(parts[0].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var dx)
                & int.TryParse(parts[1].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var dy)
                & int.TryParse(parts[2].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var ddx)
                & int.TryParse(parts[3].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var ddy);

            IntegerValidators[validInts](lineNumber);
            entries.Add((dx, dy, ddx, ddy));
        }
    }
}
