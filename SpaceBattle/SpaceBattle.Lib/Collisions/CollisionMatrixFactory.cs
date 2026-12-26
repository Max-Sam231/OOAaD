using System.Globalization;

namespace SpaceBattle.Lib
{
    public sealed class CollisionMatrixFactory
    {
        private const string ExpectedHeader = "dx,dy,ddx,ddy";

        public static ICollisionMatrix Load(TextReader reader)
        {
            ArgumentNullException.ThrowIfNull(reader);

            var header = reader.ReadLine();
            if (header is null || !string.Equals(header.Trim(), ExpectedHeader, StringComparison.Ordinal))
            {
                throw new FormatException("Collision matrix CSV must start with header 'dx,dy,ddx,ddy'.");
            }

            var entries = new HashSet<(int Dx, int Dy, int Ddx, int Ddy)>();
            var lineNumber = 1;

            while (reader.ReadLine() is { } line)
            {
                lineNumber++;
                if (string.IsNullOrWhiteSpace(line))
                {
                    continue;
                }

                var parts = line.Split(',');
                if (parts.Length != 4)
                {
                    throw new FormatException($"Invalid column count at line {lineNumber}.");
                }

                if (!int.TryParse(parts[0].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var dx)
                    || !int.TryParse(parts[1].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var dy)
                    || !int.TryParse(parts[2].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var ddx)
                    || !int.TryParse(parts[3].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var ddy))
                {
                    throw new FormatException($"Invalid integer value at line {lineNumber}.");
                }

                entries.Add((dx, dy, ddx, ddy));
            }

            return new CollisionMatrix(entries);
        }

        public static ICollisionMatrix LoadFromFile(string filePath)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(filePath);

            using var reader = new StreamReader(filePath);
            return Load(reader);
        }
    }
}
