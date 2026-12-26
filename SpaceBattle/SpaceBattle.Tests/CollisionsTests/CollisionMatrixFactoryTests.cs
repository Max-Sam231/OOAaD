using App;
using App.Scopes;
using SpaceBattle.Lib;

namespace SpaceBattle.Test
{
    public class CollisionMatrixFactoryTests : IDisposable
    {
        public CollisionMatrixFactoryTests()
        {
            new InitCommand().Execute();
            var scope = Ioc.Resolve<object>("IoC.Scope.Create");
            Ioc.Resolve<ICommand>("IoC.Scope.Current.Set", scope).Execute();
        }

        public void Dispose()
        {
            Ioc.Resolve<ICommand>("IoC.Scope.Current.Clear").Execute();
        }

        [Fact]
        public void CollisionMatrix_NullEntries_ThrowsArgumentNullException()
        {
            Assert.Throws<ArgumentNullException>(() => new CollisionMatrix(null!));
        }

        [Fact]
        public void Load_ValidCsvWithBlankLines_ParsesAndLooksUpInConstantTime()
        {
            const string csv = "dx,dy,ddx,ddy\n\n0,0,1,0\n-2,3,4,-5\n   \n";
            using var reader = new StringReader(csv);

            var matrix = CollisionMatrixFactory.Load(reader);

            Assert.Equal(2, matrix.Count);
            Assert.True(matrix.IsCollision(0, 0, 1, 0));
            Assert.True(matrix.IsCollision(-2, 3, 4, -5));
            Assert.False(matrix.IsCollision(99, 99, 0, 0));
        }

        [Fact]
        public void Load_NullReader_ThrowsArgumentNullException()
        {
            Assert.Throws<ArgumentNullException>(() => CollisionMatrixFactory.Load(null!));
        }

        [Theory]
        [InlineData("")]
        [InlineData("a,b,c,d\n")]
        [InlineData("dx,dy,ddx,ddy\n1,2,3\n")]
        [InlineData("dx,dy,ddx,ddy\n1,2,3,4,5\n")]
        [InlineData("dx,dy,ddx,ddy\nx,2,3,4\n")]
        [InlineData("dx,dy,ddx,ddy\n1,x,3,4\n")]
        [InlineData("dx,dy,ddx,ddy\n1,2,x,4\n")]
        [InlineData("dx,dy,ddx,ddy\n1,2,3,x\n")]
        public void Load_InvalidCsv_ThrowsFormatException(string csv)
        {
            using var reader = new StringReader(csv);

            Assert.Throws<FormatException>(() => CollisionMatrixFactory.Load(reader));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        public void LoadFromFile_InvalidPath_ThrowsArgumentException(string? path)
        {
            Assert.ThrowsAny<ArgumentException>(() => CollisionMatrixFactory.LoadFromFile(path!));
        }

        [Fact]
        public void LoadFromFile_RealCollisionMatrixCsv_Loads15477Entries()
        {
            var path = Path.Combine(AppContext.BaseDirectory, "Tools", "collision_matrix.csv");

            var matrix = CollisionMatrixFactory.LoadFromFile(path);

            Assert.Equal(15477, matrix.Count);
            Assert.True(matrix.IsCollision(0, 0, -8, -8));
            Assert.False(matrix.IsCollision(50, 50, 0, 0));
        }

        [Fact]
        public void RegisterIoCDependencyCollisionMatrix_AllConstructors_Work()
        {
            Assert.ThrowsAny<ArgumentException>(() => new RegisterIoCDependencyCollisionMatrix(" "));
            Assert.Throws<ArgumentNullException>(() => new RegisterIoCDependencyCollisionMatrix((ICollisionMatrix)null!));

            new RegisterIoCDependencyCollisionMatrix().Execute();
            var defaultMatrix = Ioc.Resolve<ICollisionMatrix>("Game.Collision.Matrix");
            Assert.Equal(15477, defaultMatrix.Count);
            Assert.True(Ioc.Resolve<bool>("Game.Collision.Check", 0, 0, -8, -8));

            var customScope = Ioc.Resolve<object>("IoC.Scope.Create");
            Ioc.Resolve<ICommand>("IoC.Scope.Current.Set", customScope).Execute();
            var customMatrix = new CollisionMatrix(new HashSet<(int, int, int, int)> { (1, 2, 3, 4) });
            new RegisterIoCDependencyCollisionMatrix(customMatrix).Execute();
            Assert.Same(customMatrix, Ioc.Resolve<ICollisionMatrix>("Game.Collision.Matrix"));
            Assert.True(Ioc.Resolve<bool>("Game.Collision.Check", 1, 2, 3, 4));
            Assert.False(Ioc.Resolve<bool>("Game.Collision.Check", 0, 0, 0, 0));
        }
    }
}
