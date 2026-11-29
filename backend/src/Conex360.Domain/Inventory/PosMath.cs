using System.Numerics;
using Conex360.Domain.Catalog;

namespace Conex360.Domain.Inventory;

public static class PosMath
{
    public static decimal Gross(decimal quantity, decimal price, byte scale) =>
        Round(Units(quantity, 9) * Units(price, 6), BigInteger.Pow(10, 15 - scale), scale);

    public static decimal Percent(decimal gross, decimal rate, byte scale)
    {
        if (rate > 100) throw new ArgumentException("Percent discount cannot exceed 100.");
        return Round(Units(gross, scale) * Units(rate, 6), 100_000_000, scale);
    }

    public static decimal Apportion(decimal amount, decimal take, decimal remaining, byte scale)
    {
        if (take < 0 || take > remaining) throw new ArgumentException("Allocation exceeds remaining quantity.");
        if (take == remaining) return amount;
        return Round(Units(amount, scale) * Weight(take), Weight(remaining), scale);
    }

    public static bool IsMoney(decimal value, byte scale) =>
        CatalogNumbers.Fits(value, 6) && decimal.Round(value, scale) == value;

    private static BigInteger Weight(decimal value) => new(value * 1_000_000_000m);

    private static BigInteger Units(decimal value, int scale)
    {
        if (!CatalogNumbers.Fits(value, scale == 9 ? 9 : 6) || decimal.Round(value, scale) != value)
            throw new ArgumentException("Value exceeds supported precision.");
        return new BigInteger(value * (decimal)BigInteger.Pow(10, scale));
    }

    private static decimal Round(BigInteger numerator, BigInteger denominator, byte scale)
    {
        var units = BigInteger.DivRem(numerator, denominator, out var remainder);
        if (remainder * 2 >= denominator) units++;
        if (units >= BigInteger.Pow(10, 18 + scale))
            throw new ArgumentException("Commercial amount exceeds supported precision.");
        return (decimal)units / (decimal)BigInteger.Pow(10, scale);
    }
}
