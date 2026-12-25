using App;

namespace SpaceBattle.Lib
{
    public class AdapterSourceBuilder
    {
        private static readonly Dictionary<bool, Action<Func<string>>> ThrowIfTrue = new()
        {
            [false] = static _ => { },
            [true] = static messageFactory => throw new ArgumentException(messageFactory(), "interfaceType"),
        };

        private static readonly (Func<Type, bool> IsInvalid, Func<Type, string> Message)[] ValidationRules =
        [
            (static type => !type.IsInterface, static type => $"{type.FullName} is not an interface."),
            (static type => type.GetInterfaces().Length > 0, static type => $"{type.FullName} inherits other interfaces."),
            (HasNonPropertyMembers, static type => $"{type.FullName} declares members other than properties."),
        ];

        private static readonly Dictionary<bool, Func<string, Type, string, string, IEnumerable<string>>> GetterFragments = new()
        {
            [false] = static (_, _, _, _) => [],
            [true] = static (template, interfaceType, propertyName, propertyType) =>
            [
                Render(
                    template,
                    ("PropertyType", propertyType),
                    ("GetterKey", AdapterDependencyNaming.Getter(interfaceType, propertyName))),
            ],
        };

        private static readonly Dictionary<bool, Func<string, Type, string, IEnumerable<string>>> SetterFragments = new()
        {
            [false] = static (_, _, _) => [],
            [true] = static (template, interfaceType, propertyName) =>
            [
                Render(
                    template,
                    ("SetterKey", AdapterDependencyNaming.Setter(interfaceType, propertyName))),
            ],
        };

        private static readonly Dictionary<bool, Func<Type, string>> TypeNameFormatters = new()
        {
            [false] = static type => $"global::{type.FullName!.Replace('+', '.')}",
            [true] = static type =>
            {
                var definition = type.GetGenericTypeDefinition().FullName!.Split('`')[0];
                var arguments = string.Join(", ", type.GetGenericArguments().Select(TypeName));

                return $"global::{definition.Replace('+', '.')}<{arguments}>";
            },
        };

        public string Build(Type interfaceType)
        {
            foreach (var rule in ValidationRules)
            {
                ThrowIfTrue[rule.IsInvalid(interfaceType)](() => rule.Message(interfaceType));
            }

            var properties = interfaceType.GetProperties();
            var classTemplate = Ioc.Resolve<string>("Adapters.Template.Class");
            var propertyTemplate = Ioc.Resolve<string>("Adapters.Template.Property");
            var getterTemplate = Ioc.Resolve<string>("Adapters.Template.Getter");
            var setterTemplate = Ioc.Resolve<string>("Adapters.Template.Setter");

            var renderedProperties = properties.Select(property =>
            {
                var propertyType = TypeName(property.PropertyType);
                var accessorTexts = GetterFragments[property.CanRead](getterTemplate, interfaceType, property.Name, propertyType)
                    .Concat(SetterFragments[property.CanWrite](setterTemplate, interfaceType, property.Name));

                return Render(
                    propertyTemplate,
                    ("PropertyType", propertyType),
                    ("PropertyName", property.Name),
                    ("Accessors", string.Join(Environment.NewLine, accessorTexts)));
            });

            return Render(
                classTemplate,
                ("AdapterName", AdapterDependencyNaming.AdapterTypeName(interfaceType)),
                ("InterfaceType", TypeName(interfaceType)),
                ("Properties", string.Join(Environment.NewLine, renderedProperties)));
        }

        private static bool HasNonPropertyMembers(Type interfaceType)
        {
            var accessors = interfaceType.GetProperties().SelectMany(property => property.GetAccessors());

            return interfaceType.GetMethods().Except(accessors).Any();
        }

        private static string Render(string template, params (string Name, string Value)[] values)
        {
            return values.Aggregate(template, (text, value) => text.Replace("{{" + value.Name + "}}", value.Value));
        }

        private static string TypeName(Type type)
        {
            return TypeNameFormatters[type.IsGenericType](type);
        }
    }
}
