using Conex360.Domain.Inventory;

namespace Conex360.UnitTests;

public sealed class PosMathTests
{
    [Fact]
    public void CommercialAmountsRoundOnceAndRetainFinalResidual()
    {
        Assert.Equal(10.01m, PosMath.Gross(2m, 5.0025m, 2));
        Assert.Equal(0.01m, PosMath.Percent(0.05m, 10m, 2));
        var first = PosMath.Apportion(0.05m, 1, 3, 2);
        var second = PosMath.Apportion(0.05m - first, 1, 2, 2);
        Assert.Equal(0.02m, first);
        Assert.Equal(0.02m, second);
        Assert.Equal(0.01m, PosMath.Apportion(0.05m - first - second, 1, 1, 2));
        Assert.Throws<ArgumentException>(() => PosMath.Gross(999999999999999m, 999999999999999m, 2));
        Assert.False(PosMath.IsMoney(1.001m, 2));
    }
}
