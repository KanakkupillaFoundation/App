namespace Kanakkupilla.Domain.Services;

public static class LoanAmortizationCalculator
{
    private const int MaximumTenureMonths = 1_200;

    public static decimal CalculateEmi(
        decimal principal,
        decimal annualInterestRate,
        int tenureMonths)
    {
        ValidatePrincipalAndRate(principal, annualInterestRate);
        if (tenureMonths <= 0 || tenureMonths > MaximumTenureMonths)
            throw new ArgumentOutOfRangeException(nameof(tenureMonths));
        if (annualInterestRate == 0m)
            return RoundMoney(principal / tenureMonths);

        var monthlyRate = (double)(annualInterestRate / 1200m);
        var factor = Math.Pow(1d + monthlyRate, tenureMonths);
        return RoundMoney((decimal)((double)principal * monthlyRate * factor / (factor - 1d)));
    }

    public static int CalculateTenureMonths(
        decimal principal,
        decimal annualInterestRate,
        decimal emiAmount)
    {
        ValidatePrincipalAndRate(principal, annualInterestRate);
        if (emiAmount <= 0m)
            throw new ArgumentOutOfRangeException(nameof(emiAmount));

        var balance = principal;
        for (var month = 1; month <= MaximumTenureMonths; month++)
        {
            var payment = CalculatePayment(balance, annualInterestRate, emiAmount);
            balance = payment.ClosingBalance;
            if (balance == 0m)
                return month;
        }

        throw new InvalidOperationException("The EMI does not repay this loan within 1,200 months.");
    }

    public static LoanPaymentBreakdown CalculatePayment(
        decimal openingBalance,
        decimal annualInterestRate,
        decimal plannedPayment)
    {
        ValidatePrincipalAndRate(openingBalance, annualInterestRate);
        if (plannedPayment <= 0m)
            throw new ArgumentOutOfRangeException(nameof(plannedPayment));

        var interest = RoundMoney(openingBalance * annualInterestRate / 1200m);
        var totalDue = openingBalance + interest;
        var payment = Math.Min(plannedPayment, totalDue);
        if (payment <= interest && payment < totalDue)
        {
            throw new InvalidOperationException(
                "The EMI must exceed monthly interest to reduce the outstanding principal.");
        }

        var principal = RoundMoney(payment - interest);
        var closing = RoundMoney(Math.Max(0m, openingBalance - principal));
        return new LoanPaymentBreakdown(payment, principal, interest, closing);
    }

    public static LoanAmortizationResult BuildSchedule(
        decimal openingBalance,
        decimal annualInterestRate,
        decimal emiAmount,
        int maximumMonths,
        DateOnly firstDueDate,
        int dueDayOfMonth)
    {
        ValidatePrincipalAndRate(openingBalance, annualInterestRate);
        if (maximumMonths <= 0 || maximumMonths > MaximumTenureMonths)
            throw new ArgumentOutOfRangeException(nameof(maximumMonths));
        if (dueDayOfMonth is < 1 or > 31)
            throw new ArgumentOutOfRangeException(nameof(dueDayOfMonth));

        var rows = new List<LoanAmortizationRow>(maximumMonths);
        var balance = openingBalance;
        var totalInterest = 0m;
        var dueDate = firstDueDate;
        for (var installment = 1; installment <= maximumMonths && balance > 0m; installment++)
        {
            var payment = CalculatePayment(balance, annualInterestRate, emiAmount);
            totalInterest = RoundMoney(totalInterest + payment.InterestComponent);
            rows.Add(new LoanAmortizationRow(
                installment,
                dueDate,
                balance,
                payment.PaymentAmount,
                payment.PrincipalComponent,
                payment.InterestComponent,
                payment.ClosingBalance,
                totalInterest));
            balance = payment.ClosingBalance;
            dueDate = AddMonthClamped(dueDate, dueDayOfMonth);
        }

        return new LoanAmortizationResult(rows, balance, totalInterest, balance == 0m);
    }

    private static void ValidatePrincipalAndRate(decimal principal, decimal annualInterestRate)
    {
        if (principal <= 0m)
            throw new ArgumentOutOfRangeException(nameof(principal));
        if (annualInterestRate is < 0m or > 100m)
            throw new ArgumentOutOfRangeException(nameof(annualInterestRate));
    }

    private static DateOnly AddMonthClamped(DateOnly date, int dayOfMonth)
    {
        var nextMonth = date.AddMonths(1);
        return new DateOnly(
            nextMonth.Year,
            nextMonth.Month,
            Math.Min(dayOfMonth, DateTime.DaysInMonth(nextMonth.Year, nextMonth.Month)));
    }

    private static decimal RoundMoney(decimal value)
        => decimal.Round(value, 2, MidpointRounding.AwayFromZero);
}

public sealed record LoanPaymentBreakdown(
    decimal PaymentAmount,
    decimal PrincipalComponent,
    decimal InterestComponent,
    decimal ClosingBalance);

public sealed record LoanAmortizationRow(
    int InstallmentNumber,
    DateOnly DueDate,
    decimal OpeningBalance,
    decimal PaymentAmount,
    decimal PrincipalComponent,
    decimal InterestComponent,
    decimal ClosingBalance,
    decimal CumulativeInterest);

public sealed record LoanAmortizationResult(
    IReadOnlyList<LoanAmortizationRow> Rows,
    decimal RemainingBalance,
    decimal TotalInterest,
    bool IsFullyAmortized);
