using App;

namespace SpaceBattle.Lib
{
    public class RegisterIoCDependencyTransactions : ICommand
    {
        private readonly EnumerableGameObjectRepository _repository;
        private readonly ICommandReceiver _receiver;

        public RegisterIoCDependencyTransactions()
            : this(new EnumerableGameObjectRepository(), new Game())
        {
        }

        public RegisterIoCDependencyTransactions(
            EnumerableGameObjectRepository repository,
            ICommandReceiver receiver)
        {
            ArgumentNullException.ThrowIfNull(repository);
            ArgumentNullException.ThrowIfNull(receiver);

            _repository = repository;
            _receiver = receiver;
        }

        public void Execute()
        {
            var transactions = new GameTransactions();
            var transactionalRepository = new TransactionalGameObjectRepository(_repository);
            var transactionalReceiver = new TransactionalCommandReceiver(_receiver);
            transactions.RegisterParticipant(transactionalRepository);
            transactions.RegisterParticipant(transactionalReceiver);

            Register("Game.Transactions", _ => transactions);
            Register(
                "Game.Item.Transactional",
                args => new TransactionalGameItem((IDictionary<string, object>)args[0], transactions));
            Register(
                "Game.Item.Create",
                args =>
                {
                    var backing = args.Length == 0
                        ? new Dictionary<string, object>()
                        : new Dictionary<string, object>((IDictionary<string, object>)args[0]);
                    return new TransactionalGameItem(backing, transactions);
                });
            Register(
                "Commands.InTransaction",
                args => new InTransactionCommand((ICommand)args[0], transactions));
            Register("Game.Repository.ReadOnly", _ => transactionalRepository);
            Register("Game.Repository.Writable", _ => transactionalRepository);
            Register("Game.Command.Receiver", _ => transactionalReceiver);
        }

        private static void Register(string dependency, Func<object[], object> strategy)
        {
            Ioc.Resolve<ICommand>("IoC.Register", dependency, strategy).Execute();
        }
    }
}
