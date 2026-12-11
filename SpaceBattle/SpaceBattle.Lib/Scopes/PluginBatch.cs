using System.Runtime.Loader;
using App;

namespace SpaceBattle.Lib
{
    public sealed class PluginBatch
    {
        public ScopedAssemblyCatalog Catalog { get; }

        public IReadOnlyList<ICommand> RegistrationCommands { get; }

        public AssemblyLoadContext LoadContext { get; }

        public PluginBatch(ScopedAssemblyCatalog catalog, IReadOnlyList<ICommand> registrationCommands)
            : this(catalog, registrationCommands, AssemblyLoadContext.Default)
        {
        }

        public PluginBatch(
            ScopedAssemblyCatalog catalog,
            IReadOnlyList<ICommand> registrationCommands,
            AssemblyLoadContext loadContext)
        {
            ArgumentNullException.ThrowIfNull(catalog);
            ArgumentNullException.ThrowIfNull(registrationCommands);
            ArgumentNullException.ThrowIfNull(loadContext);

            Catalog = catalog;
            RegistrationCommands = registrationCommands;
            LoadContext = loadContext;
        }
    }
}
