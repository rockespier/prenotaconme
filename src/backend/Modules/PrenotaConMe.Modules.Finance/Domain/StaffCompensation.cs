using PrenotaConMe.Shared.Domain;

namespace PrenotaConMe.Modules.Finance.Domain;

/// <summary>F4-07: how a staff member is paid (Italian salons).</summary>
public enum CompensationKind
{
    /// <summary>Keeps <see cref="StaffCompensation.Percent"/> of what they bill; the business pays it as a cost.</summary>
    Commission,

    /// <summary>
    /// Affitto poltrona: pays the business <see cref="StaffCompensation.Amount"/> a month and keeps all they bill, so
    /// their appointments are left out of the business's income and reports; the rent is income.
    /// </summary>
    ChairRent,

    /// <summary>Dipendente (CCNL): <see cref="StaffCompensation.Amount"/> is the total monthly cost for the business.</summary>
    Employee,
}

public enum BonusKind
{
    None,

    /// <summary>Fixed amount every month.</summary>
    Fixed,

    /// <summary>Percent of what the employee billed that month.</summary>
    Percent,
}

/// <summary>
/// F4-07: a staff member's pay from <see cref="From"/> (a 1st) until the next row of the same person, so changing it
/// never rewrites months already closed. One row per person and month.
/// </summary>
public sealed class StaffCompensation : TenantEntity
{
    public const decimal MaxAmount = 1_000_000m;

    private StaffCompensation()
    {
    }

    public Guid StaffMemberId { get; private set; }

    public DateOnly From { get; private set; }

    public CompensationKind Kind { get; private set; }

    /// <summary>Commission: share the staff member keeps (0–100).</summary>
    public decimal? Percent { get; private set; }

    /// <summary>ChairRent: monthly rent received. Employee: monthly cost (gross salary + contributions + 1/12 of the 13th).</summary>
    public decimal? Amount { get; private set; }

    /// <summary>Employee only.</summary>
    public BonusKind Bonus { get; private set; }

    /// <summary>Employee bonus: euros a month (<see cref="BonusKind.Fixed"/>) or percent of billing (<see cref="BonusKind.Percent"/>).</summary>
    public decimal? BonusValue { get; private set; }

    public static StaffCompensation Create(Guid staffMemberId, DateOnly from) =>
        new() { StaffMemberId = staffMemberId, From = Expense.FirstOfMonth(from) };

    /// <summary>Inputs must already be validated (<see cref="CompensationRules.Validate"/>); unused fields are cleared.</summary>
    public void Update(CompensationKind kind, decimal? percent, decimal? amount, BonusKind bonus, decimal? bonusValue)
    {
        Kind = kind;
        Percent = kind == CompensationKind.Commission ? percent : null;
        Amount = kind == CompensationKind.Commission ? null : amount;
        Bonus = kind == CompensationKind.Employee ? bonus : BonusKind.None;
        BonusValue = Bonus == BonusKind.None ? null : bonusValue;
    }

    /// <summary>
    /// What the business pays this person in a month in which they billed <paramref name="sales"/> (0 for chair rent,
    /// whose rent is income instead).
    /// </summary>
    public decimal CostFor(decimal sales) => Kind switch
    {
        CompensationKind.Commission => Math.Round(sales * (Percent ?? 0) / 100m, 2),
        CompensationKind.Employee => (Amount ?? 0) + Bonus switch
        {
            BonusKind.Fixed => BonusValue ?? 0,
            BonusKind.Percent => Math.Round(sales * (BonusValue ?? 0) / 100m, 2),
            _ => 0m,
        },
        _ => 0m,
    };

    /// <summary>The row in effect in <paramref name="month"/> (a 1st) for each staff member that has one.</summary>
    public static Dictionary<Guid, StaffCompensation> InEffect(IEnumerable<StaffCompensation> all, DateOnly month) =>
        all.Where(c => c.From <= month)
            .GroupBy(c => c.StaffMemberId)
            .ToDictionary(g => g.Key, g => g.MaxBy(c => c.From)!);
}

public static class CompensationRules
{
    /// <summary>Error codes by field, empty when valid.</summary>
    public static IEnumerable<(string Field, string Code)> Validate(
        CompensationKind kind, decimal? percent, decimal? amount, BonusKind bonus, decimal? bonusValue)
    {
        if (!Enum.IsDefined(kind))
        {
            yield return ("kind", "compensation.kind");
            yield break;
        }

        if (kind == CompensationKind.Commission && percent is not (> 0 and <= 100))
        {
            yield return ("percent", "compensation.percent");
        }

        if (kind != CompensationKind.Commission && amount is not (> 0 and <= StaffCompensation.MaxAmount))
        {
            yield return ("amount", "compensation.amount");
        }

        if (kind == CompensationKind.Employee)
        {
            var bonusOk = bonus switch
            {
                BonusKind.None => true,
                BonusKind.Fixed => bonusValue is > 0 and <= StaffCompensation.MaxAmount,
                BonusKind.Percent => bonusValue is > 0 and <= 100,
                _ => false,
            };
            if (!bonusOk)
            {
                yield return ("bonusValue", "compensation.bonus");
            }
        }
    }
}
