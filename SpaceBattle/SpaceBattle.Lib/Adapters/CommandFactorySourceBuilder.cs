using App;

namespace SpaceBattle.Lib
{
    public class CommandFactorySourceBuilder
    {
        private static readonly Dictionary<bool, Action<Func<string>>> ThrowIfTrue = new()
        {
            [false] = static _ => { },
            [true] = static messageFactory => throw new ArgumentException(messageFactory(), "commandType"),
        };

        private static readonly (Func<Type, bool> IsInvalid, Func<Type, string> Message)[] ValidationRules =
        [
            (static type => !typeof(ICommand).IsAssignableFrom(type), static type => $"{type.FullName} does not implement ICommand."),
            (static type => type.GetConstructors().Length != 1, static type => $"{type.FullName} must have exactly one public constructor."),
            (static type => type.GetConstructors()[0].GetParameters().Length != 1, static type => $"The constructor of {type.FullName} must take exactly one interface parameter."),
            (static type => !type.GetConstructors()[0].GetParameters()[0].ParameterType.IsInterface, static type => $"The constructor of {type.FullName} must take exactly one interface parameter."),
        ];

        public string Build(Type commandType)
        {
            foreach (var rule in ValidationRules)
            {
                ThrowIfTrue[rule.IsInvalid(commandType)](() => rule.Message(commandType));
            }

            var interfaceType = commandType.GetConstructors()[0].GetParameters()[0].ParameterType;

            return Ioc.Resolve<string>("Adapters.Template.CommandFactory")
                .Replace("{{FactoryName}}", commandType.Name + "Factory")
                .Replace("{{CommandType}}", "global::" + commandType.FullName!.Replace('+', '.'))
                .Replace("{{InterfaceType}}", "global::" + interfaceType.FullName!.Replace('+', '.'))
                .Replace("{{AdapterKey}}", AdapterDependencyNaming.Adapter(interfaceType));
        }
    }
}
