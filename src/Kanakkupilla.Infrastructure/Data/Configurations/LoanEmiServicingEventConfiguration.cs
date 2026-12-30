using Kanakkupilla.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Kanakkupilla.Infrastructure.Data.Configurations;

public sealed class LoanEmiServicingEventConfiguration : IEntityTypeConfiguration<LoanEmiServicingEvent>
{
    public void Configure(EntityTypeBuilder<LoanEmiServicingEvent> builder)
    {
        builder.HasKey(item => item.Id);
        builder.Property(item => item.Id).ValueGeneratedNever();
        builder.Property(item => item.EventType).HasConversion<string>().HasMaxLength(30).IsRequired();
        builder.Property(item => item.PaymentAmount).HasColumnType("decimal(18,2)");
        builder.Property(item => item.PrincipalComponent).HasColumnType("decimal(18,2)");
        builder.Property(item => item.InterestComponent).HasColumnType("decimal(18,2)");
        builder.Property(item => item.PrepaymentStrategy).HasConversion<string>().HasMaxLength(30);
        builder.Property(item => item.RateChangeStrategy).HasConversion<string>().HasMaxLength(30);
        builder.Property(item => item.PreviousOutstandingAmount).HasColumnType("decimal(18,2)").IsRequired();
        builder.Property(item => item.NewOutstandingAmount).HasColumnType("decimal(18,2)").IsRequired();
        builder.Property(item => item.PreviousAnnualInterestRate).HasColumnType("decimal(9,4)").IsRequired();
        builder.Property(item => item.NewAnnualInterestRate).HasColumnType("decimal(9,4)").IsRequired();
        builder.Property(item => item.PreviousEmiAmount).HasColumnType("decimal(18,2)").IsRequired();
        builder.Property(item => item.NewEmiAmount).HasColumnType("decimal(18,2)").IsRequired();
        builder.Property(item => item.Note).HasMaxLength(300).IsRequired();
        builder.Property(item => item.RecordedAtUtc).IsRequired();

        builder.ToTable(table =>
        {
            table.HasCheckConstraint(
                "CK_LoanEmiServicingEvents_Snapshot",
                "PreviousOutstandingAmount >= 0 AND NewOutstandingAmount >= 0 AND " +
                "PreviousAnnualInterestRate >= 0 AND PreviousAnnualInterestRate <= 100 AND " +
                "NewAnnualInterestRate >= 0 AND NewAnnualInterestRate <= 100 AND " +
                "PreviousEmiAmount >= 0 AND NewEmiAmount >= 0 AND " +
                "PreviousRemainingMonths >= 0 AND NewRemainingMonths >= 0");
            table.HasCheckConstraint(
                "CK_LoanEmiServicingEvents_PaymentShape",
                "((EventType = 'ScheduledPayment' OR EventType = 'Prepayment') AND " +
                "TransactionId IS NOT NULL AND CAST(PaymentAmount AS REAL) > 0 AND " +
                "CAST(PrincipalComponent AS REAL) >= 0 AND CAST(InterestComponent AS REAL) >= 0 AND " +
                "ABS(CAST(PaymentAmount AS REAL) - CAST(PrincipalComponent AS REAL) - " +
                "CAST(InterestComponent AS REAL)) < 0.005) OR " +
                "((EventType = 'RateChanged' OR EventType = 'ClosedExternally' OR EventType = 'Reopened') AND " +
                "TransactionId IS NULL AND PaymentAmount IS NULL AND PrincipalComponent IS NULL AND " +
                "InterestComponent IS NULL)");
            table.HasCheckConstraint(
                "CK_LoanEmiServicingEvents_StrategyShape",
                "(EventType = 'Prepayment' AND PrepaymentStrategy IS NOT NULL AND RateChangeStrategy IS NULL) OR " +
                "(EventType = 'RateChanged' AND PrepaymentStrategy IS NULL AND RateChangeStrategy IS NOT NULL) OR " +
                "((EventType = 'ScheduledPayment' OR EventType = 'ClosedExternally' OR EventType = 'Reopened') AND " +
                "PrepaymentStrategy IS NULL AND RateChangeStrategy IS NULL)");
        });

        builder.HasIndex(item => item.UserId);
        builder.HasIndex(item => new { item.LoanEmiId, item.RecordedAtUtc });
        builder.HasIndex(item => item.TransactionId).IsUnique().HasFilter("TransactionId IS NOT NULL");
        builder.HasIndex(item => new { item.LoanEmiId, item.EffectiveDate })
            .IsUnique()
            .HasFilter("EventType = 'ScheduledPayment'")
            .HasDatabaseName("UX_LoanEmiServicingEvents_ScheduledPayment_Date");

        builder.HasOne(item => item.User)
            .WithMany()
            .HasForeignKey(item => item.UserId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(item => item.LoanEmi)
            .WithMany(loan => loan.ServicingEvents)
            .HasForeignKey(item => item.LoanEmiId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(item => item.Transaction)
            .WithOne(transaction => transaction.LoanEmiServicingEvent)
            .HasForeignKey<LoanEmiServicingEvent>(item => item.TransactionId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
