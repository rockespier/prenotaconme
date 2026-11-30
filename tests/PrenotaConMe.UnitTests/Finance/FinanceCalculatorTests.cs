using PrenotaConMe.Modules.Finance;
using PrenotaConMe.Modules.Finance.Domain;
using PrenotaConMe.Modules.Scheduling.Domain;

namespace PrenotaConMe.UnitTests.Finance;

public sealed class FinanceCalculatorTests
{
    private static readonly TimeZoneInfo Rome = TimeZoneInfo.FindSystemTimeZoneById("Europe/Rome");
    private static readonly DateOnly November = new(2026, 11, 1);
    private static readonly DateTimeOffset Now = new(2026, 11, 20, 12, 0, 0, TimeSpan.Zero);
    private static readonly Guid Mario = Guid.NewGuid();
    private static readonly Guid Luigi = Guid.NewGuid();

    private static FinanceAppointment At(Guid staff, string service, decimal price, AppointmentStatus status, int day, decimal? charged = null)
    {
        var start = new DateTimeOffset(2026, 11, day, 9, 0, 0, TimeSpan.Zero);
        return new FinanceAppointment(staff, service, price, charged, status, start, start.AddMinutes(30));
    }

    [Fact]
    public void Income_counts_charged_amounts_and_unmarked_past_appointments_but_not_no_shows_or_future_ones()
    {
        var appointments = new[]
        {
            At(Mario, "Taglio", 20m, AppointmentStatus.Completed, 3, charged: 25m),
            At(Mario, "Taglio", 20m, AppointmentStatus.Confirmed, 4),
            At(Luigi, "Barba", 12m, AppointmentStatus.NoShow, 5),
            At(Luigi, "Barba", 12m, AppointmentStatus.Confirmed, 25),
        };

        var report = FinanceCalculator.Build(November, null, Rome, Now, appointments, [], [], [], new Dictionary<Guid, string> { [Mario] = "Mario", [Luigi] = "Luigi" });

        Assert.Equal(45m, report.Totals.Income);
        Assert.Equal((2, 1), (report.Totals.Appointments, report.Totals.NoShows));
        Assert.Equal(12m, report.ExpectedIncome);
        Assert.Equal(1, report.Unmarked);
        var mario = report.Staff[0];
        Assert.Equal(("Mario", 2, 45m), (mario.Name, mario.Appointments, mario.Sales));
        Assert.Equal(new FinanceServiceLineDto("Taglio", 2, 45m), Assert.Single(mario.Services));
        Assert.Equal((0, 1), (report.Staff[1].Appointments, report.Staff[1].NoShows));
        Assert.Equal(25m, report.Days[2].Income);
    }

    [Fact]
    public void Fixed_expenses_repeat_every_month_until_they_end_and_variable_ones_count_once()
    {
        var rent = Expense.Create(ExpenseKind.Fixed, "Affitto", 800m, null, new DateOnly(2026, 9, 15), new DateOnly(2026, 11, 3));
        var products = Expense.Create(ExpenseKind.Variable, "Prodotti", 120m, null, new DateOnly(2026, 11, 10), null);
        var old = Expense.Create(ExpenseKind.Variable, "Ottobre", 50m, null, new DateOnly(2026, 10, 31), null);
        var appointments = new[] { At(Mario, "Taglio", 1000m, AppointmentStatus.Completed, 2) };

        var november = FinanceCalculator.Totals(appointments, [rent, products, old], [], November, Now);
        var december = FinanceCalculator.Totals([], [rent, products, old], [], November.AddMonths(1), Now);

        Assert.Equal((800m, 120m, 80m), (november.FixedExpenses, november.VariableExpenses, november.Net));
        Assert.Equal((0m, 0m), (december.FixedExpenses, december.VariableExpenses));
        Assert.Equal(new DateOnly(2026, 9, 1), rent.Date);
    }

    private static StaffCompensation Pay(Guid staff, DateOnly from, CompensationKind kind, decimal? percent = null, decimal? amount = null,
        BonusKind bonus = BonusKind.None, decimal? bonusValue = null)
    {
        var compensation = StaffCompensation.Create(staff, from);
        compensation.Update(kind, percent, amount, bonus, bonusValue);
        return compensation;
    }

    [Fact]
    public void Commissions_and_employee_costs_are_staff_costs_and_chair_rent_replaces_the_renters_appointments()
    {
        var anna = Guid.NewGuid();
        var appointments = new[]
        {
            At(Mario, "Taglio", 100m, AppointmentStatus.Completed, 3),
            At(Luigi, "Taglio", 200m, AppointmentStatus.Completed, 3),
            At(anna, "Colore", 500m, AppointmentStatus.Completed, 4),
        };
        StaffCompensation[] pay =
        [
            Pay(Mario, new DateOnly(2026, 1, 1), CompensationKind.Commission, percent: 60m),
            Pay(Luigi, new DateOnly(2026, 6, 1), CompensationKind.Employee, amount: 1800m, bonus: BonusKind.Percent, bonusValue: 10m),
            Pay(anna, new DateOnly(2026, 11, 1), CompensationKind.ChairRent, amount: 400m),
        ];
        var names = new Dictionary<Guid, string> { [Mario] = "Mario", [Luigi] = "Luigi", [anna] = "Anna" };

        var report = FinanceCalculator.Build(November, null, Rome, Now, appointments, appointments, [], pay, names);

        // Anna's 500 is hers: the business gets her 400 rent instead.
        Assert.Equal(300m + 400m, report.Totals.Income);
        Assert.Equal(400m, report.Totals.ChairRent);
        Assert.Equal(60m + 1800m + 20m, report.Totals.StaffCosts);
        Assert.Equal(700m - 1880m, report.Totals.Net);
        Assert.Equal(2, report.Totals.Appointments);
        Assert.DoesNotContain(report.Staff, s => s.Name == "Anna");
        Assert.DoesNotContain(report.Services, s => s.ServiceName == "Colore");
        Assert.Equal(
            [("Mario", CompensationKind.Commission, 60m), ("Anna", CompensationKind.ChairRent, 400m), ("Luigi", CompensationKind.Employee, 1820m)],
            report.Compensations.Select(c => (c.Name, c.Kind, c.Amount)));

        // October: Anna was not on chair rent yet, so her appointments count and she costs nothing.
        Assert.Equal(800m, report.Previous.Income);
        Assert.Equal(60m + 1820m, report.Previous.StaffCosts);
    }

    [Fact]
    public void A_new_compensation_applies_from_its_month_and_leaves_earlier_months_alone()
    {
        StaffCompensation[] pay =
        [
            Pay(Mario, new DateOnly(2026, 3, 20), CompensationKind.Commission, percent: 50m),
            Pay(Mario, new DateOnly(2026, 11, 5), CompensationKind.Employee, amount: 1500m, bonus: BonusKind.Fixed, bonusValue: 100m),
        ];
        var appointments = new[] { At(Mario, "Taglio", 100m, AppointmentStatus.Completed, 2) };

        var october = FinanceCalculator.Totals(appointments, [], pay, November.AddMonths(-1), Now);
        var november = FinanceCalculator.Totals(appointments, [], pay, November, Now);
        var february = FinanceCalculator.Totals(appointments, [], pay, new DateOnly(2026, 2, 1), Now);

        Assert.Equal(50m, october.StaffCosts);
        Assert.Equal(1600m, november.StaffCosts);
        Assert.Equal(0m, february.StaffCosts);
        Assert.Equal(new DateOnly(2026, 3, 1), pay[0].From);
    }

    [Theory]
    [InlineData(CompensationKind.Commission, null, null, BonusKind.None, null, "percent")]
    [InlineData(CompensationKind.Commission, 120.0, null, BonusKind.None, null, "percent")]
    [InlineData(CompensationKind.ChairRent, null, 0.0, BonusKind.None, null, "amount")]
    [InlineData(CompensationKind.Employee, null, 1500.0, BonusKind.Percent, 150.0, "bonusValue")]
    [InlineData(CompensationKind.Employee, null, 1500.0, BonusKind.Fixed, null, "bonusValue")]
    public void Invalid_compensations_are_refused(
        CompensationKind kind, double? percent, double? amount, BonusKind bonus, double? bonusValue, string field)
    {
        var errors = CompensationRules.Validate(kind, (decimal?)percent, (decimal?)amount, bonus, (decimal?)bonusValue);

        Assert.Contains(errors, e => e.Field == field);
    }

    [Fact]
    public void A_valid_employee_with_a_bonus_passes()
    {
        Assert.Empty(CompensationRules.Validate(CompensationKind.Employee, null, 1500m, BonusKind.Percent, 5m));
    }
}
