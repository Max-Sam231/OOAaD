using SpaceBattle.Lib;

namespace SpaceBattle.Test
{
    public class SectorGridTests
    {
        [Theory]
        [InlineData(0)]
        [InlineData(-5)]
        public void Constructor_InvalidSectorSize_ThrowsArgumentOutOfRangeException(int size)
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => new SectorGrid(size));
        }

        [Fact]
        public void UpdateRemoveAndGetNeighborIds_HandlesNegativeCoordsMovesAndEmptyBucketCleanup()
        {
            var grid = new SectorGrid();
            Assert.Throws<ArgumentNullException>(() => grid.UpdateObject(1, null!));
            Assert.Empty(grid.GetNeighborIds(999));

            grid.RemoveObject(999);

            grid.UpdateObject(1, new Vector(0, 0));
            grid.UpdateObject(1, new Vector(5, 5));
            grid.UpdateObject(2, new Vector(-1, -1));
            grid.UpdateObject(3, new Vector(40, 40));

            Assert.True(grid.Contains(1));
            Assert.True(grid.Contains(2));
            Assert.True(grid.Contains(3));

            var neighborsOf1 = grid.GetNeighborIds(1);
            Assert.Single(neighborsOf1);
            Assert.Contains(2, neighborsOf1);

            grid.UpdateObject(1, new Vector(41, 41));
            var neighborsAfterMove = grid.GetNeighborIds(1);
            Assert.Single(neighborsAfterMove);
            Assert.Contains(3, neighborsAfterMove);

            grid.RemoveObject(2);
            Assert.False(grid.Contains(2));
            grid.Clear();
            Assert.False(grid.Contains(1));
            Assert.False(grid.Contains(3));
        }

        [Fact]
        public void SectorGrid_CommitAndRollbackOutsideTransaction_ThrowInvalidOperationException()
        {
            var grid = new SectorGrid();

            Assert.Throws<InvalidOperationException>(() => grid.Commit());
            Assert.Throws<InvalidOperationException>(() => grid.Rollback());
        }

        [Fact]
        public void SectorGrid_TwoPhaseTransactions_RollbackAndNestedCommitRestoreExactState()
        {
            var grid = new SectorGrid(20);
            grid.UpdateObject(1, new Vector(0, 0));
            grid.UpdateObject(2, new Vector(5, 0));

            grid.Begin();
            grid.UpdateObject(1, new Vector(40, 0));
            grid.UpdateObject(3, new Vector(45, 0));
            grid.RemoveObject(2);
            Assert.Contains(3, grid.GetNeighborIds(1));
            Assert.False(grid.Contains(2));
            grid.Rollback();

            Assert.True(grid.Contains(1));
            Assert.True(grid.Contains(2));
            Assert.False(grid.Contains(3));
            Assert.Contains(2, grid.GetNeighborIds(1));

            grid.Begin();
            grid.Clear();
            Assert.False(grid.Contains(1));
            Assert.False(grid.Contains(2));
            grid.Rollback();

            Assert.True(grid.Contains(1));
            Assert.True(grid.Contains(2));

            grid.Begin();
            grid.UpdateObject(1, new Vector(40, 0));
            grid.Begin();
            grid.UpdateObject(1, new Vector(80, 0));
            grid.UpdateObject(4, new Vector(85, 0));
            grid.Commit();
            grid.Commit();

            Assert.True(grid.Contains(4));
            Assert.Contains(4, grid.GetNeighborIds(1));

            grid.Begin();
            grid.UpdateObject(5, new Vector(0, 0));
            grid.RemoveObject(5);
            grid.Rollback();
            Assert.False(grid.Contains(5));
        }
    }
}
