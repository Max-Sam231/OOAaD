using System.Runtime.Loader;
using App;
using App.Scopes;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using SpaceBattle.Lib;
using Xunit;

namespace SpaceBattle.Test
{
    public class AdaptersScopesStateRefactoringTests : IDisposable
    {
        private readonly object _rootScope;
        private readonly List<string> _tempDirs = [];

        public AdaptersScopesStateRefactoringTests()
        {
            new InitCommand().Execute();
            Ioc.Resolve<ICommand>("IoC.Scope.Current.Clear").Execute();
            _rootScope = Ioc.Resolve<object>("IoC.Scope.Current");

            var scope = Ioc.Resolve<object>("IoC.Scope.Create", _rootScope);
            Ioc.Resolve<ICommand>("IoC.Scope.Current.Set", scope).Execute();

            new RegisterIoCDependencyAdapterFactory().Execute();
        }

        public void Dispose()
        {
            Ioc.Resolve<ICommand>("IoC.Scope.Current.Clear").Execute();

            foreach (var dir in _tempDirs)
            {
                if (Directory.Exists(dir))
                {
                    Directory.Delete(dir, recursive: true);
                }
            }
        }

        private string CreateTempDir()
        {
            var dir = Path.Combine(Path.GetTempPath(), "SpaceBattle.AdaptersScopesTests." + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            _tempDirs.Add(dir);
            return dir;
        }

        [Fact]
        public void AdapterSourceBuilder_ValidationRules_ThrowExactArgumentException()
        {
            var builder = new AdapterSourceBuilder();

            var nonInterface = Assert.Throws<ArgumentException>(() => builder.Build(typeof(string)));
            Assert.Equal("interfaceType", nonInterface.ParamName);
            Assert.Contains("is not an interface.", nonInterface.Message);

            var inheriting = Assert.Throws<ArgumentException>(() => builder.Build(typeof(ITestInheriting)));
            Assert.Equal("interfaceType", inheriting.ParamName);
            Assert.Contains("inherits other interfaces.", inheriting.Message);

            var withMethod = Assert.Throws<ArgumentException>(() => builder.Build(typeof(ITestWithMethod)));
            Assert.Equal("interfaceType", withMethod.ParamName);
            Assert.Contains("declares members other than properties.", withMethod.Message);
        }

        [Fact]
        public void AdapterSourceBuilder_AccessorAndGenericTables_RenderExpectedFragments()
        {
            var builder = new AdapterSourceBuilder();

            var movingSource = builder.Build(typeof(ITestMovingObject));
            Assert.Contains("SpaceBattle.Test.ITestMovingObject.Position.Set", movingSource);
            Assert.Contains("SpaceBattle.Test.ITestMovingObject.Velocity", movingSource);
            Assert.DoesNotContain("Velocity.Set", movingSource);

            var writeOnlySource = builder.Build(typeof(ITestWriteOnly));
            Assert.Contains("SpaceBattle.Test.ITestWriteOnly.Value.Set", writeOnlySource);
            Assert.DoesNotContain("\"SpaceBattle.Test.ITestWriteOnly.Value\"", writeOnlySource);

            var genericSource = builder.Build(typeof(ITestGenericProperty));
            Assert.Contains("global::System.Collections.Generic.IDictionary<global::System.String, global::System.Object>", genericSource);
        }

        [Fact]
        public void RegisterIoCDependencyAdapter_DispatchTables_HandleAllPropertyAndDependencyCases()
        {
            Assert.Throws<ArgumentNullException>(() => new RegisterIoCDependencyAdapter(null!));

            new RegisterIoCDependencyAdapter(typeof(ITestMovingObject)).Execute();
            new RegisterIoCDependencyAdapter(typeof(ITestWriteOnly)).Execute();

            var gameItem = new Dictionary<string, object>
            {
                ["Position"] = new Vector(2, 3),
                ["Speed"] = 5,
            };

            var moving = Ioc.Resolve<ITestMovingObject>("Adapters.ITestMovingObject", gameItem);
            Assert.Equal(new Vector(2, 3), moving.Position);
            Assert.Equal(new Vector(5, 0), moving.Velocity);
            moving.Position = new Vector(9, 10);
            Assert.Equal(new Vector(9, 10), gameItem["Position"]);

            var writeOnlyItem = new Dictionary<string, object>();
            Ioc.Resolve<ITestWriteOnly>("Adapters.ITestWriteOnly", writeOnlyItem).Value = 42;
            Assert.Equal(42, writeOnlyItem["Value"]);

            Assert.Throws<InvalidOperationException>(
                () => new RegisterIoCDependencyAdapter(typeof(ITestDuplicatedDependency)).Execute());
            Assert.Throws<InvalidOperationException>(
                () => new RegisterIoCDependencyAdapter(typeof(ITestMissingStrategy)).Execute());
        }

        [Theory]
        [InlineData(typeof(TestNotACommand), "does not implement ICommand.")]
        [InlineData(typeof(TestTwoConstructorsCommand), "must have exactly one public constructor.")]
        [InlineData(typeof(TestNoParameterCommand), "must take exactly one interface parameter.")]
        [InlineData(typeof(TestNonInterfaceParameterCommand), "must take exactly one interface parameter.")]
        public void CommandFactorySourceBuilder_ValidationRules_ThrowExactArgumentException(Type commandType, string expectedFragment)
        {
            var builder = new CommandFactorySourceBuilder();

            var ex = Assert.Throws<ArgumentException>(() => builder.Build(commandType));
            Assert.Equal("commandType", ex.ParamName);
            Assert.Contains(expectedFragment, ex.Message);
        }

        [Fact]
        public void CommandFactorySourceBuilder_ValidCommand_RendersFactorySource()
        {
            var source = new CommandFactorySourceBuilder().Build(typeof(TestMoveCommand));

            Assert.Contains("class TestMoveCommandFactory", source);
            Assert.Contains("Adapters.ITestMovingObject", source);
        }

        [Fact]
        public void GeneratedCodeCompiler_Guards_HandleInvalidMultipleAndValidSources()
        {
            var compiler = new GeneratedCodeCompiler();

            Assert.Throws<InvalidOperationException>(() => compiler.Compile<IAdapterFactory>("class Broken {"));
            Assert.Throws<InvalidOperationException>(() => compiler.Compile<IAdapterFactory>("public class Empty { }"));

            var source = new AdapterSourceBuilder().Build(typeof(ITestMovingObject));
            var factory = compiler.Compile<IAdapterFactory>(source);
            Assert.IsAssignableFrom<ITestMovingObject>(factory.Create(new Dictionary<string, object>()));
        }

        [Fact]
        public void GameBaseScopeBuilder_RegistrationStrategies_HandleEmptyNonEmptyAndThrowingCommands()
        {
            var builder = new GameBaseScopeBuilder();
            var catalog = ScopedAssemblyCatalogFactory.CreateDefault();
            var baseInit = new DelegatingCommand(() =>
                Ioc.Resolve<ICommand>("IoC.Register", "Base.Marker", (Func<object[], object>)(_ => "base")).Execute());

            var emptyScope = builder.Build(_rootScope, baseInit, catalog, Array.Empty<ICommand>());
            var emptyDict = (IDictionary<string, Func<object[], object>>)emptyScope;
            Assert.False(emptyDict.ContainsKey("IoC.Register"));

            var registration = new DelegatingCommand(() =>
                Ioc.Resolve<ICommand>("IoC.Register", "Plugin.Key", (Func<object[], object>)(_ => 77)).Execute());
            var populatedScope = builder.Build(_rootScope, baseInit, catalog, [registration]);
            var populatedDict = (IDictionary<string, Func<object[], object>>)populatedScope;
            Assert.False(populatedDict.ContainsKey("IoC.Register"));

            var resolved = 0;
            new InSeparateScopeCommand(
                populatedScope,
                new DelegatingCommand(() => resolved = Ioc.Resolve<int>("Plugin.Key"))).Execute();
            Assert.Equal(77, resolved);

            var failingScope = Ioc.Resolve<object>("IoC.Scope.Create", _rootScope);
            Assert.Throws<InvalidOperationException>(() => builder.Build(
                failingScope,
                baseInit,
                catalog,
                [new DelegatingCommand(() => throw new InvalidOperationException("boom"))]));
        }

        [Fact]
        public void PluginLoaderFactory_DirectoryGuards_HandleMissingAndExistingDirectories()
        {
            var loader = new PluginLoaderFactory();
            var missingDir = Path.Combine(Path.GetTempPath(), "SpaceBattle.Missing." + Guid.NewGuid().ToString("N"));
            Assert.Throws<DirectoryNotFoundException>(() => loader.Load(missingDir));

            var emptyDir = CreateTempDir();
            var batch = loader.Load(emptyDir);
            Assert.True(batch.LoadContext.IsCollectible);
            Assert.Empty(batch.RegistrationCommands);
            batch.LoadContext.Unload();
        }

        [Fact]
        public void ScopedAssemblyCatalogFactory_FromAssemblies_FiltersOutEmptyLocations()
        {
            var compilation = CSharpCompilation.Create(
                "InMemoryFilterCheck." + Guid.NewGuid().ToString("N"),
                [CSharpSyntaxTree.ParseText("public class FilterMarker { }")],
                ScopedAssemblyCatalogFactory.CreateDefault().MetadataReferences,
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

            using var stream = new MemoryStream();
            Assert.True(compilation.Emit(stream).Success);
            stream.Seek(0, SeekOrigin.Begin);

            var alc = new AssemblyLoadContext("FilterCheckAlc." + Guid.NewGuid().ToString("N"), isCollectible: true);
            var inMemoryAssembly = alc.LoadFromStream(stream);
            var diskAssembly = typeof(Vector).Assembly;

            var catalog = ScopedAssemblyCatalogFactory.FromAssemblies([diskAssembly, inMemoryAssembly]);
            Assert.Equal(2, catalog.Assemblies.Count);
            Assert.Single(catalog.MetadataReferences);
            alc.Unload();
        }

        [Fact]
        public void GameObjectRepository_GetSetRemove_PreserveKeyNotFoundContracts()
        {
            var repository = new GameObjectRepository();
            var item = new Dictionary<string, object> { ["Id"] = 1 };

            Assert.Throws<KeyNotFoundException>(() => repository.Get(1));
            Assert.Throws<KeyNotFoundException>(() => repository.Remove(1));

            repository.Set(1, item);
            Assert.Same(item, repository.Get(1));

            repository.Remove(1);
            Assert.Throws<KeyNotFoundException>(() => repository.Get(1));
            Assert.Throws<KeyNotFoundException>(() => repository.Remove(1));
        }

        [Fact]
        public void EnumerableGameObjectRepository_IdsGetSetRemove_PreserveKeyNotFoundContracts()
        {
            var repository = new EnumerableGameObjectRepository();
            var item = new Dictionary<string, object> { ["Id"] = 10 };

            Assert.Empty(repository.Ids);
            Assert.Throws<KeyNotFoundException>(() => repository.Get(10));
            Assert.Throws<KeyNotFoundException>(() => repository.Remove(10));

            repository.Set(10, item);
            Assert.Equal(new[] { 10 }, repository.Ids.ToArray());
            Assert.Same(item, repository.Get(10));

            repository.Remove(10);
            Assert.Empty(repository.Ids);
            Assert.Throws<KeyNotFoundException>(() => repository.Get(10));
            Assert.Throws<KeyNotFoundException>(() => repository.Remove(10));
        }

        [Fact]
        public void RegisterIoCDependencyServerThread_InboxFactories_HandleZeroOneAndExtraArgs()
        {
            new RegisterIoCDependencyServerThread().Execute();

            var unbounded = Ioc.Resolve<ServerThread>("Server.Thread.Create");
            var ranUnbounded = false;
            unbounded.Receive(new TestActionCommand(() => ranUnbounded = true));
            Ioc.Resolve<ICommand>("Server.Thread.Stop.Soft", unbounded).Execute();
            unbounded.Start();
            Assert.True(unbounded.Join(TimeSpan.FromSeconds(5)));
            Assert.True(ranUnbounded);

            var bounded = Ioc.Resolve<ServerThread>("Server.Thread.Create", 1, "ignored");
            Assert.True(bounded.TryReceive(new TestActionCommand(() => { })));
            Assert.False(bounded.TryReceive(new TestActionCommand(() => { })));
            Ioc.Resolve<ICommand>("Server.Thread.Stop.Hard", bounded).Execute();
            bounded.Start();
            Assert.True(bounded.Join(TimeSpan.FromSeconds(5)));

            Assert.Throws<ArgumentOutOfRangeException>(() => Ioc.Resolve<ServerThread>("Server.Thread.Create", 0));
            Assert.Throws<ArgumentOutOfRangeException>(() => Ioc.Resolve<ServerThread>("Server.Thread.Create", -2));
        }
    }
}
