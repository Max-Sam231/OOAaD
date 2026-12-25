using System.Reflection;
using App;

namespace SpaceBattle.Lib
{
    public class RegisterIoCDependencyAdapter : ICommand
    {
        private static readonly Dictionary<bool, Action<Type, string, Func<string, Func<object[], object>>>> GetterRegistrars = new()
        {
            [false] = static (_, _, _) => { },
            [true] = static (interfaceType, name, strategyFactory) =>
                Register(AdapterDependencyNaming.Getter(interfaceType, name), strategyFactory(name)),
        };

        private static readonly Dictionary<bool, Action<Type, string>> SetterRegistrars = new()
        {
            [false] = static (_, _) => { },
            [true] = static (interfaceType, name) =>
                Register(
                    AdapterDependencyNaming.Setter(interfaceType, name),
                    args => new GameItemPropertySetting((IDictionary<string, object>)args[0], name, args[1])),
        };

        private static readonly Func<Type, string, IReadOnlyList<DependencyAttribute>, Func<object[], object>>[] GetterStrategyResolvers =
        [
            static (_, propertyName, _) =>
                args => ((IDictionary<string, object>)args[0])[propertyName],
            static (_, _, declared) =>
            {
                var method = declared[0].StrategyType.GetMethod(declared[0].StrategyMethodName)
                    ?? throw new InvalidOperationException($"Strategy method {declared[0].StrategyType.FullName}.{declared[0].StrategyMethodName} is not found.");

                return method.CreateDelegate<Func<object[], object>>();
            },
            static (interfaceType, propertyName, _) =>
                throw new InvalidOperationException($"More than one [Dependency] is declared for {interfaceType.FullName}.{propertyName}."),
        ];

        private readonly Type _interfaceType;

        public RegisterIoCDependencyAdapter(Type interfaceType)
        {
            ArgumentNullException.ThrowIfNull(interfaceType);
            _interfaceType = interfaceType;
        }

        public void Execute()
        {
            var factory = Ioc.Resolve<IAdapterFactory>("Adapters.Factory", _interfaceType);

            Register(
                AdapterDependencyNaming.Adapter(_interfaceType),
                args => factory.Create((IDictionary<string, object>)args[0]));

            foreach (var property in _interfaceType.GetProperties())
            {
                var name = property.Name;

                GetterRegistrars[property.CanRead](_interfaceType, name, GetterStrategy);
                SetterRegistrars[property.CanWrite](_interfaceType, name);
            }
        }

        private Func<object[], object> GetterStrategy(string propertyName)
        {
            var declared = Ioc.Resolve<ScopedAssemblyCatalog>("Adapters.Assemblies").Assemblies
                .SelectMany(assembly => assembly.GetCustomAttributes<DependencyAttribute>())
                .Where(dependency => dependency.InterfaceType == _interfaceType && dependency.PropertyName == propertyName)
                .ToList();

            return GetterStrategyResolvers[Math.Min(declared.Count, 2)](_interfaceType, propertyName, declared);
        }

        private static void Register(string dependency, Func<object[], object> strategy)
        {
            Ioc.Resolve<ICommand>("IoC.Register", dependency, strategy).Execute();
        }
    }
}
