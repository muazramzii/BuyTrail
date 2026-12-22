namespace ProcureFlow.Domain.Common;

public abstract class Entity
{
    public Guid Id { get; protected set; } = Guid.CreateVersion7();
}

/// <summary>A mutable root guarded by a SQL Server rowversion.</summary>
public abstract class Aggregate : Entity
{
    public byte[] RowVersion { get; private set; } = [];
}

/// <summary>Marks records that may be inserted but never updated or deleted.</summary>
public interface IAppendOnly;

public static class Money
{
    public static decimal Round(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);
    public static decimal LineNet(decimal quantity, decimal unitPrice) => Round(quantity * unitPrice);
    public static decimal Tax(decimal net, decimal taxRate) => Round(net * taxRate / 100m);
    public static string Format(decimal value) => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"RM {value:N2}");
}
