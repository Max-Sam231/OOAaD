using App;
using App.Scopes;
using NSubstitute;
using SpaceBattle.Lib;
using Xunit;

namespace SpaceBattle.Test
{
    public class Full2PcTransactionsTests
    {
        public Full2PcTransactionsTests()
        {
            try
            {
                _ = Ioc.Resolve<object>("IoC.Scope.Current");
            }
            catch
            {
                new InitCommand().Execute();
            }

            var scope = Ioc.Resolve<object>("IoC.Scope.Create");
            Ioc.Resolve<ICommand>("IoC.Scope.Current.Set", scope).Execute();
        }

        [Fact]
        public void KeyComparer_UsesReferenceEqualityForItemAndOrdinalForKey()
        {
            var comparer = GameTransactionsKeyFactory.Comparer;
            var itemA = new ReferenceTrickDictionary { ["Fuel"] = 10 };
            var itemB = new ReferenceTrickDictionary { ["Fuel"] = 10 };

            Assert.Equal(itemA, itemB);
            Assert.True(comparer.Equals((itemA, "Fuel"), (itemA, "Fuel")));
            Assert.False(comparer.Equals((itemA, "Fuel"), (itemA, "Ammo")));
            Assert.False(comparer.Equals((itemA, "Fuel"), (itemB, "Fuel")));
            Assert.Equal(comparer.GetHashCode((itemA, "Fuel")), comparer.GetHashCode((itemA, "Fuel")));

            var tx = new GameTransactions();
            var wrappedA = new TransactionalGameItem(itemA, tx);
            var wrappedB = new TransactionalGameItem(itemB, tx);

            tx.Begin();
            wrappedA["Fuel"] = 99;

            Assert.Equal(99, wrappedA["Fuel"]);
            Assert.Equal(10, wrappedB["Fuel"]);
            tx.Rollback();
        }

        [Fact]
        public void TransactionalGameItem_Tombstones_NestedTransactions_IndexerAndView_BehaveConsistently()
        {
            var stored = new Dictionary<string, object>
            {
                ["Fuel"] = 10,
                ["Shield"] = "on",
                ["Tag"] = "alpha",
            };
            var tx = new GameTransactions();
            var item = new TransactionalGameItem(stored, tx);

            Assert.False(item.Remove("MissingOutside"));
            Assert.False(item.Remove(new KeyValuePair<string, object>("MissingOutside", 1)));
            Assert.False(item.Remove(new KeyValuePair<string, object>("Fuel", 999)));
            Assert.Throws<KeyNotFoundException>(() => _ = item["MissingOutside"]);

            tx.Begin();
            Assert.False(item.Remove("MissingInside"));
            Assert.False(item.Remove(new KeyValuePair<string, object>("Fuel", 999)));
            Assert.True(item.Remove("Shield"));
            Assert.False(item.ContainsKey("Shield"));
            Assert.False(item.TryGetValue("Shield", out _));
            Assert.Throws<KeyNotFoundException>(() => _ = item["Shield"]);

            tx.Begin();
            item["Shield"] = "recharged";
            Assert.True(item.ContainsKey("Shield"));
            Assert.Equal("recharged", item["Shield"]);
            Assert.True(item.Remove(new KeyValuePair<string, object>("Tag", "alpha")));
            Assert.False(item.ContainsKey("Tag"));
            var innerView = item.View();
            Assert.Equal("recharged", innerView["Shield"]);
            Assert.False(innerView.ContainsKey("Tag"));
            tx.Rollback();

            Assert.False(item.ContainsKey("Shield"));
            Assert.True(item.ContainsKey("Tag"));

            tx.Begin();
            item.Add("Shield", "restored");
            item["Ephemeral"] = 42;
            Assert.True(item.Remove("Ephemeral"));
            tx.Commit();

            Assert.Equal("restored", item["Shield"]);
            Assert.False(item.ContainsKey("Ephemeral"));

            tx.Commit();

            Assert.Equal("restored", stored["Shield"]);
            Assert.Equal("alpha", stored["Tag"]);
            Assert.False(stored.ContainsKey("Ephemeral"));

            tx.Begin();
            item.Clear();
            Assert.Empty(item.View());
            tx.Commit();
            Assert.Empty(stored);
        }

        [Fact]
        public void GameTransactions_CommitOrder_AppliesPropertiesThenRepositoryThenOutbox()
        {
            var order = new List<string>();
            var stored = new TrackingDictionary(order);
            stored.Seed("Ammo", 1);
            var tx = new GameTransactions();
            var item = new TransactionalGameItem(stored, tx);

            Assert.Throws<ArgumentNullException>(() => tx.RegisterParticipant(null!));

            var repoParticipant = new RecordingParticipant("repo", order);
            var outboxParticipant = new RecordingParticipant("outbox", order);
            tx.RegisterParticipant(repoParticipant);
            tx.RegisterParticipant(outboxParticipant);

            tx.Begin();
            item["Ammo"] = 0;
            tx.Commit();

            Assert.Equal(
                new[] { "repo:begin", "outbox:begin", "prop:set:Ammo", "repo:commit", "outbox:commit" },
                order);
        }

        [Fact]
        public void TransactionalGameObjectRepository_SupportsOutsideNestedRollbackCommitAndEphemeralSetThenRemove()
        {
            Assert.Throws<ArgumentNullException>(() => new TransactionalGameObjectRepository(null!));

            var inner = new EnumerableGameObjectRepository();
            var tx = new GameTransactions();
            var repo = new TransactionalGameObjectRepository(inner);
            tx.RegisterParticipant(repo);

            Assert.Throws<ArgumentNullException>(() => repo.Set(1, null!));

            var ship = new Dictionary<string, object> { ["Type"] = "Ship" };
            var decoy = new Dictionary<string, object> { ["Type"] = "Decoy" };
            repo.Set(1, ship);
            repo.Set(2, decoy);
            Assert.Same(ship, repo.Get(1));
            Assert.Equal(new[] { 1, 2 }, repo.Ids.Order());
            repo.Remove(2);
            Assert.Equal(new[] { 1 }, repo.Ids.Order());
            Assert.Throws<KeyNotFoundException>(() => repo.Remove(999));

            tx.Begin();
            Assert.Throws<KeyNotFoundException>(() => repo.Remove(999));

            var torpedo = new Dictionary<string, object> { ["Type"] = "Torpedo" };
            repo.Set(10, torpedo);
            Assert.Same(torpedo, repo.Get(10));
            Assert.Equal(new[] { 1, 10 }, repo.Ids.Order());

            tx.Begin();
            repo.Remove(1);
            Assert.Throws<KeyNotFoundException>(() => repo.Get(1));
            Assert.Throws<KeyNotFoundException>(() => repo.Remove(1));
            Assert.Equal(new[] { 10 }, repo.Ids.Order());
            tx.Rollback();

            Assert.Same(ship, repo.Get(1));

            tx.Begin();
            var ephemeral = new Dictionary<string, object> { ["Type"] = "Mine" };
            repo.Set(99, ephemeral);
            repo.Remove(99);
            repo.Remove(1);
            tx.Commit();

            Assert.Throws<KeyNotFoundException>(() => repo.Get(99));
            Assert.Throws<KeyNotFoundException>(() => repo.Get(1));
            Assert.Equal(new[] { 10 }, repo.Ids.Order());
            Assert.Equal(new[] { 1 }, inner.Ids.Order());

            tx.Commit();

            Assert.Equal(new[] { 10 }, inner.Ids.Order());
            Assert.Same(torpedo, inner.Get(10));
        }

        [Fact]
        public void TransactionalCommandReceiver_StagesCommandsAcrossNestedTransactionsAndFlushesOnlyOnOuterCommit()
        {
            Assert.Throws<ArgumentNullException>(() => new TransactionalCommandReceiver(null!));

            var delivered = new List<string>();
            var inner = new DelegatingCommandReceiver(cmd => cmd.Execute());
            var tx = new GameTransactions();
            var outbox = new TransactionalCommandReceiver(inner);
            tx.RegisterParticipant(outbox);

            Assert.Throws<ArgumentNullException>(() => outbox.Receive(null!));

            outbox.Receive(new TestActionCommand(() => delivered.Add("outside")));
            Assert.Equal(new[] { "outside" }, delivered);

            tx.Begin();
            outbox.Receive(new TestActionCommand(() => delivered.Add("outer-1")));

            tx.Begin();
            outbox.Receive(new TestActionCommand(() => delivered.Add("inner-aborted")));
            tx.Rollback();

            tx.Begin();
            outbox.Receive(new TestActionCommand(() => delivered.Add("inner-committed")));
            tx.Commit();

            outbox.Receive(new TestActionCommand(() => delivered.Add("outer-2")));
            Assert.Equal(new[] { "outside" }, delivered);

            tx.Commit();
            Assert.Equal(new[] { "outside", "outer-1", "inner-committed", "outer-2" }, delivered);

            tx.Begin();
            outbox.Receive(new TestActionCommand(() => delivered.Add("never")));
            tx.Rollback();
            Assert.Equal(new[] { "outside", "outer-1", "inner-committed", "outer-2" }, delivered);
        }

        [Fact]
        public void Full2Pc_PhantomEntityRollback_RestoresPropertiesRepositoryAndDiscardsOutbox()
        {
            var rawRepo = new EnumerableGameObjectRepository();
            var executedQueue = new List<string>();
            var rawReceiver = new DelegatingCommandReceiver(cmd => cmd.Execute());

            Assert.Throws<ArgumentNullException>(() => new RegisterIoCDependencyTransactions(null!, rawReceiver));
            Assert.Throws<ArgumentNullException>(() => new RegisterIoCDependencyTransactions(rawRepo, null!));

            new RegisterIoCDependencyTransactions(rawRepo, rawReceiver).Execute();

            var emptyItem = Ioc.Resolve<IDictionary<string, object>>("Game.Item.Create");
            Assert.Empty(emptyItem);

            var ship = Ioc.Resolve<IDictionary<string, object>>(
                "Game.Item.Create",
                new Dictionary<string, object> { ["Ammo"] = 1, ["Shield"] = "on" });
            var writableRepo = Ioc.Resolve<IWritableGameObjectRepository>("Game.Repository.Writable");
            var readRepo = Ioc.Resolve<IReadOnlyGameObjectRepository>("Game.Repository.ReadOnly");
            var receiver = Ioc.Resolve<ICommandReceiver>("Game.Command.Receiver");
            writableRepo.Set(1, ship);

            var failingShoot = Ioc.Resolve<ICommand>(
                "Commands.InTransaction",
                new TestActionCommand(() =>
                {
                    ship["Ammo"] = 0;
                    ship.Remove("Shield");
                    var projectile = Ioc.Resolve<IDictionary<string, object>>(
                        "Game.Item.Create",
                        new Dictionary<string, object> { ["ObjectType"] = "Torpedo" });
                    writableRepo.Set(50, projectile);
                    receiver.Receive(new TestActionCommand(() => executedQueue.Add("launch-50")));
                    throw new InvalidOperationException("spawn failed");
                }));

            Assert.Throws<InvalidOperationException>(failingShoot.Execute);

            Assert.Equal(1, ship["Ammo"]);
            Assert.Equal("on", ship["Shield"]);
            Assert.Throws<KeyNotFoundException>(() => readRepo.Get(50));
            Assert.Empty(executedQueue);

            var succeedingShoot = Ioc.Resolve<ICommand>(
                "Commands.InTransaction",
                new TestActionCommand(() =>
                {
                    ship["Ammo"] = 0;
                    var projectile = Ioc.Resolve<IDictionary<string, object>>(
                        "Game.Item.Create",
                        new Dictionary<string, object> { ["ObjectType"] = "Torpedo" });
                    writableRepo.Set(51, projectile);
                    receiver.Receive(new TestActionCommand(() => executedQueue.Add("launch-51")));
                }));

            succeedingShoot.Execute();

            Assert.Equal(0, ship["Ammo"]);
            Assert.Equal("Torpedo", readRepo.Get(51)["ObjectType"]);
            Assert.Equal(new[] { "launch-51" }, executedQueue);
        }

        private sealed class ReferenceTrickDictionary : Dictionary<string, object>
        {
            public override bool Equals(object? obj) => obj is ReferenceTrickDictionary;

            public override int GetHashCode() => 42;
        }

        private sealed class TrackingDictionary : IDictionary<string, object>
        {
            private readonly Dictionary<string, object> _inner = new Dictionary<string, object>();
            private readonly List<string> _order;

            public TrackingDictionary(List<string> order)
            {
                _order = order;
            }

            public void Seed(string key, object value) => _inner[key] = value;

            public object this[string key]
            {
                get => _inner[key];
                set
                {
                    _order.Add("prop:set:" + key);
                    _inner[key] = value;
                }
            }

            public ICollection<string> Keys => _inner.Keys;

            public ICollection<object> Values => _inner.Values;

            public int Count => _inner.Count;

            public bool IsReadOnly => false;

            public void Add(string key, object value) => _inner.Add(key, value);

            public void Add(KeyValuePair<string, object> item) => ((ICollection<KeyValuePair<string, object>>)_inner).Add(item);

            public void Clear() => _inner.Clear();

            public bool Contains(KeyValuePair<string, object> item) => _inner.Contains(item);

            public bool ContainsKey(string key) => _inner.ContainsKey(key);

            public void CopyTo(KeyValuePair<string, object>[] array, int arrayIndex) =>
                ((ICollection<KeyValuePair<string, object>>)_inner).CopyTo(array, arrayIndex);

            public IEnumerator<KeyValuePair<string, object>> GetEnumerator() => _inner.GetEnumerator();

            public bool Remove(string key) => _inner.Remove(key);

            public bool Remove(KeyValuePair<string, object> item) =>
                ((ICollection<KeyValuePair<string, object>>)_inner).Remove(item);

            public bool TryGetValue(string key, out object value) => _inner.TryGetValue(key, out value!);

            System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => _inner.GetEnumerator();
        }

        private sealed class RecordingParticipant : ITransactionParticipant
        {
            private readonly string _name;
            private readonly List<string> _order;

            public RecordingParticipant(string name, List<string> order)
            {
                _name = name;
                _order = order;
            }

            public void Begin() => _order.Add(_name + ":begin");

            public void Commit() => _order.Add(_name + ":commit");

            public void Rollback() => _order.Add(_name + ":rollback");
        }
    }
}
