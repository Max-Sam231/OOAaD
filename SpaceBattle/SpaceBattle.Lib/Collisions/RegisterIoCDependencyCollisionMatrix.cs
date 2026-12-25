using App;

namespace SpaceBattle.Lib
{
    public sealed class RegisterIoCDependencyCollisionMatrix : ICommand
    {
        private readonly Func<ICollisionMatrix> _loader;

        public RegisterIoCDependencyCollisionMatrix()
            : this(Path.Combine(AppContext.BaseDirectory, "Tools", "collision_matrix.csv"))
        {
        }

        public RegisterIoCDependencyCollisionMatrix(string filePath)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(filePath);

            _loader = () => CollisionMatrixFactory.LoadFromFile(filePath);
        }

        public RegisterIoCDependencyCollisionMatrix(ICollisionMatrix matrix)
        {
            ArgumentNullException.ThrowIfNull(matrix);

            _loader = () => matrix;
        }

        public void Execute()
        {
            var matrix = _loader();

            Register("Game.Collision.Matrix", _ => matrix);
            Register(
                "Game.Collision.Check",
                args => matrix.IsCollision((int)args[0], (int)args[1], (int)args[2], (int)args[3]));
        }

        private static void Register(string dependency, Func<object[], object> strategy)
        {
            Ioc.Resolve<ICommand>("IoC.Register", dependency, strategy).Execute();
        }
    }
}
