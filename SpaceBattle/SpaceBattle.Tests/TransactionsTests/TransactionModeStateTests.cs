using App;
using SpaceBattle.Lib;

namespace SpaceBattle.Test
{
    public class TransactionModeStateTests
    {
        [Fact]
        public void TransactionModeState_CoversDirectActiveAndNestedTransitions()
        {
            var tx = new GameTransactions();
            var raw = new Dictionary<string, object> { ["a"] = 1, ["b"] = 2 };
            var item = new TransactionalGameItem(raw, tx);

            Assert.False(tx.IsActive);
            Assert.Throws<InvalidOperationException>(tx.Commit);
            Assert.Throws<InvalidOperationException>(tx.Rollback);
            Assert.False(tx.TryWrite(raw, "a", 9));
            Assert.False(tx.TryRemove(raw, "a"));
            Assert.False(tx.TryRead(raw, "a", out _, out var isDeleted));
            Assert.False(isDeleted);

            item["a"] = 10;
            Assert.Equal(10, raw["a"]);
            Assert.True(item.Remove("b"));
            Assert.False(item.Remove("missing"));
            item.Clear();
            Assert.Empty(raw);

            raw["k1"] = 1;
            raw["k2"] = 2;
            tx.Begin();
            Assert.True(tx.IsActive);
            Assert.True(tx.TryWrite(raw, "tw", 42));
            Assert.True(tx.TryRemove(raw, "tw"));
            Assert.False(tx.TryRead(raw, "tw", out _, out isDeleted));
            Assert.True(isDeleted);
            item["k1"] = 100;
            item["k3"] = 3;
            Assert.True(item.Remove("k2"));
            Assert.False(tx.TryRead(raw, "k2", out _, out isDeleted));
            Assert.True(isDeleted);

            tx.Begin();
            item["k1"] = 200;
            Assert.True(tx.TryRead(raw, "k1", out var nestedVal, out _));
            Assert.Equal(200, nestedVal);
            Assert.False(tx.TryRead(raw, "missing", out _, out isDeleted));
            Assert.False(isDeleted);
            tx.Commit();

            Assert.Equal(200, item["k1"]);
            Assert.Equal(3, item["k3"]);
            Assert.False(item.ContainsKey("k2"));

            tx.Begin();
            item.Clear();
            Assert.Empty(item.View());
            tx.Rollback();

            Assert.Equal(200, item["k1"]);
            tx.Commit();

            Assert.Equal(200, raw["k1"]);
            Assert.Equal(3, raw["k3"]);
            Assert.False(raw.ContainsKey("k2"));
        }

        [Fact]
        public void RepositoryAndReceiverModeStates_CoverDirectActiveAndNestedTransitions()
        {
            var innerRepo = new EnumerableGameObjectRepository();
            innerRepo.Set(1, new Dictionary<string, object> { ["v"] = 1 });
            var repo = new TransactionalGameObjectRepository(innerRepo);

            Assert.Throws<InvalidOperationException>(repo.Commit);
            Assert.Throws<InvalidOperationException>(repo.Rollback);

            repo.Set(2, new Dictionary<string, object> { ["v"] = 2 });
            repo.Remove(2);
            Assert.Single(repo.Ids);

            repo.Begin();
            repo.Set(3, new Dictionary<string, object> { ["v"] = 3 });
            repo.Remove(1);
            Assert.Throws<KeyNotFoundException>(() => repo.Get(1));
            Assert.Throws<KeyNotFoundException>(() => repo.Remove(99));

            repo.Begin();
            repo.Set(4, new Dictionary<string, object> { ["v"] = 4 });
            repo.Remove(3);
            Assert.Equal(new[] { 4 }, repo.Ids.ToArray());
            repo.Commit();

            Assert.Equal(4, repo.Get(4)["v"]);
            repo.Commit();

            Assert.Equal(new[] { 4 }, innerRepo.Ids.ToArray());

            var received = new List<string>();
            var innerReceiver = new ImmediateReceiver();
            var receiver = new TransactionalCommandReceiver(innerReceiver);

            Assert.Throws<InvalidOperationException>(receiver.Commit);
            Assert.Throws<InvalidOperationException>(receiver.Rollback);

            receiver.Receive(new DelegatingCommand(() => received.Add("direct")));
            Assert.Equal(new[] { "direct" }, received);

            receiver.Begin();
            receiver.Receive(new DelegatingCommand(() => received.Add("outer")));
            receiver.Begin();
            receiver.Receive(new DelegatingCommand(() => received.Add("inner")));
            receiver.Commit();
            Assert.Single(received);
            receiver.Commit();

            Assert.Equal(new[] { "direct", "outer", "inner" }, received);
        }

        private sealed class ImmediateReceiver : ICommandReceiver
        {
            public void Receive(ICommand command)
            {
                command.Execute();
            }
        }
    }
}
