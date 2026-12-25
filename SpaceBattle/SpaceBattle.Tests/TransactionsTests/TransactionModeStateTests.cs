using SpaceBattle.Lib;
using Xunit;

namespace SpaceBattle.Test
{
    public class TransactionModeStateTests
    {
        [Fact]
        public void GameTransactions_DirectAndActiveModes_HandleTryWriteTryRemoveAndTryRead()
        {
            var stored = new Dictionary<string, object>
            {
                ["Fuel"] = 10,
                ["Shield"] = "on",
            };
            var other = new Dictionary<string, object>
            {
                ["Fuel"] = 1,
            };
            var tx = new GameTransactions();

            Assert.False(tx.IsActive);
            Assert.False(tx.TryWrite(stored, "Fuel", 5));
            Assert.False(tx.TryRemove(stored, "Shield"));
            Assert.False(tx.TryRead(stored, "Fuel", out var directValue, out var directDeleted));
            Assert.Null(directValue);
            Assert.False(directDeleted);

            var directItem = new TransactionalGameItem(stored, tx);
            Assert.Empty(directItem.View().Except(stored));
            Assert.Equal(10, stored["Fuel"]);
            Assert.Equal("on", stored["Shield"]);

            tx.Begin();

            Assert.True(tx.IsActive);
            Assert.True(tx.TryWrite(stored, "Fuel", 7));
            Assert.True(tx.TryWrite(other, "Fuel", 2));
            Assert.True(tx.TryRemove(stored, "Shield"));

            Assert.True(tx.TryRead(stored, "Fuel", out var outerFuel, out var outerFuelDeleted));
            Assert.Equal(7, outerFuel);
            Assert.False(outerFuelDeleted);

            Assert.False(tx.TryRead(stored, "Shield", out var outerShield, out var outerShieldDeleted));
            Assert.Null(outerShield);
            Assert.True(outerShieldDeleted);

            Assert.False(tx.TryRead(stored, "Missing", out var outerMissing, out var outerMissingDeleted));
            Assert.Null(outerMissing);
            Assert.False(outerMissingDeleted);

            var viewWithOtherItemWrites = directItem.View();
            Assert.Equal(7, viewWithOtherItemWrites["Fuel"]);
            Assert.False(viewWithOtherItemWrites.ContainsKey("Shield"));

            tx.Begin();

            Assert.True(tx.TryRead(stored, "Fuel", out var nestedFuel, out var nestedFuelDeleted));
            Assert.Equal(7, nestedFuel);
            Assert.False(nestedFuelDeleted);

            Assert.False(tx.TryRead(stored, "Shield", out var nestedShield, out var nestedShieldDeleted));
            Assert.Null(nestedShield);
            Assert.True(nestedShieldDeleted);

            Assert.True(tx.TryWrite(stored, "Ammo", 3));
            tx.Commit();

            Assert.True(tx.IsActive);
            Assert.True(tx.TryRead(stored, "Ammo", out var mergedAmmo, out var mergedAmmoDeleted));
            Assert.Equal(3, mergedAmmo);
            Assert.False(mergedAmmoDeleted);

            tx.Commit();

            Assert.False(tx.IsActive);
            Assert.Equal(7, stored["Fuel"]);
            Assert.Equal(3, stored["Ammo"]);
            Assert.False(stored.ContainsKey("Shield"));
            Assert.Equal(2, other["Fuel"]);
        }

        [Fact]
        public void GameTransactions_NestedRollbackAndDirectRemove_PreserveStateTransitions()
        {
            var stored = new Dictionary<string, object> { ["Alpha"] = 1 };
            var tx = new GameTransactions();
            var item = new TransactionalGameItem(stored, tx);

            tx.Begin();
            item["Beta"] = 2;
            tx.Begin();
            item["Gamma"] = 3;
            Assert.False(item.Remove("Missing"));
            Assert.True(item.Remove("Beta"));
            Assert.False(item.Remove("Beta"));
            tx.Rollback();

            Assert.Equal(2, item["Beta"]);
            Assert.False(item.ContainsKey("Gamma"));
            tx.Rollback();

            Assert.False(tx.IsActive);
            Assert.False(stored.ContainsKey("Beta"));
            Assert.True(item.Remove("Alpha"));
            Assert.False(item.Remove("Alpha"));
            Assert.Empty(stored);
        }

        [Fact]
        public void TransactionalGameObjectRepository_DirectCommitAndRollback_ThrowInvalidOperationException()
        {
            var inner = new EnumerableGameObjectRepository();
            var repo = new TransactionalGameObjectRepository(inner);

            Assert.Throws<InvalidOperationException>(repo.Commit);
            Assert.Throws<InvalidOperationException>(repo.Rollback);
            Assert.Throws<KeyNotFoundException>(() => repo.Get(42));
            Assert.Throws<KeyNotFoundException>(() => repo.Remove(42));
        }

        [Fact]
        public void TransactionalGameObjectRepository_NestedFrames_TransitionBackToDirectMode()
        {
            var inner = new EnumerableGameObjectRepository();
            var repo = new TransactionalGameObjectRepository(inner);
            var ship1 = new Dictionary<string, object> { ["Name"] = "One" };
            var ship2 = new Dictionary<string, object> { ["Name"] = "Two" };
            var ship3 = new Dictionary<string, object> { ["Name"] = "Three" };

            repo.Set(1, ship1);
            repo.Begin();
            repo.Set(2, ship2);

            repo.Begin();
            Assert.Same(ship1, repo.Get(1));
            Assert.Same(ship2, repo.Get(2));
            Assert.Throws<KeyNotFoundException>(() => repo.Get(99));
            repo.Remove(1);
            repo.Set(3, ship3);
            Assert.Throws<KeyNotFoundException>(() => repo.Get(1));
            Assert.Throws<KeyNotFoundException>(() => repo.Remove(1));
            Assert.Equal(new[] { 2, 3 }, repo.Ids.Order());
            repo.Commit();

            Assert.Throws<KeyNotFoundException>(() => repo.Get(1));
            Assert.Same(ship2, repo.Get(2));
            Assert.Same(ship3, repo.Get(3));
            repo.Commit();

            Assert.Throws<InvalidOperationException>(repo.Commit);
            Assert.Equal(new[] { 2, 3 }, inner.Ids.Order());
            Assert.Same(ship2, inner.Get(2));
            Assert.Same(ship3, inner.Get(3));
            Assert.Throws<KeyNotFoundException>(() => inner.Get(1));
        }

        [Fact]
        public void TransactionalGameObjectRepository_RemoveExistingAndEphemeral_CommitCleanly()
        {
            var inner = new EnumerableGameObjectRepository();
            var repo = new TransactionalGameObjectRepository(inner);
            var existing = new Dictionary<string, object> { ["Kind"] = "Ship" };
            var ephemeral = new Dictionary<string, object> { ["Kind"] = "Mine" };

            repo.Set(1, existing);
            repo.Begin();
            repo.Set(2, ephemeral);
            repo.Remove(2);
            repo.Remove(1);
            repo.Commit();

            Assert.Empty(inner.Ids);

            repo.Begin();
            Assert.Throws<KeyNotFoundException>(() => repo.Remove(1));
            repo.Set(3, existing);
            repo.Rollback();

            Assert.Empty(inner.Ids);
            Assert.Throws<InvalidOperationException>(repo.Rollback);
        }

        [Fact]
        public void TransactionalCommandReceiver_DirectCommitAndRollback_ThrowInvalidOperationException()
        {
            var delivered = new List<string>();
            var receiver = new TransactionalCommandReceiver(new DelegatingCommandReceiver(cmd => cmd.Execute()));

            Assert.Throws<InvalidOperationException>(receiver.Commit);
            Assert.Throws<InvalidOperationException>(receiver.Rollback);

            receiver.Receive(new TestActionCommand(() => delivered.Add("direct")));
            Assert.Equal(new[] { "direct" }, delivered);
        }

        [Fact]
        public void TransactionalCommandReceiver_CommitTransitionsToParentBeforeFlushing()
        {
            var delivered = new List<string>();
            TransactionalCommandReceiver receiver = null!;
            receiver = new TransactionalCommandReceiver(new DelegatingCommandReceiver(cmd => cmd.Execute()));

            receiver.Begin();
            receiver.Receive(new TestActionCommand(() =>
            {
                delivered.Add("outer-commit");
                receiver.Receive(new TestActionCommand(() => delivered.Add("reentrant-direct")));
            }));
            receiver.Begin();
            receiver.Receive(new TestActionCommand(() => delivered.Add("inner-commit")));
            receiver.Commit();

            Assert.Empty(delivered);

            receiver.Commit();

            Assert.Equal(new[] { "outer-commit", "reentrant-direct", "inner-commit" }, delivered);
            Assert.Throws<InvalidOperationException>(receiver.Commit);
        }
    }
}
