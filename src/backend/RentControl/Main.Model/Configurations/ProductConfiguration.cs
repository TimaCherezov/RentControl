using Main.Model.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Main.Model.Configurations;

public class ProductConfiguration : IEntityTypeConfiguration<Product>
{
    public void Configure(EntityTypeBuilder<Product> builder)
    {
        builder.Property(p => p.Name).HasMaxLength(50);
        builder.Property(p => p.MarketValue).HasPrecision(18, 2);
        builder.Property(p => p.DepositOverride).HasPrecision(18, 2);
        builder.Property(p => p.DailyRate).HasPrecision(18, 2);
        builder.Property(p => p.HourlyRate).HasPrecision(18, 2);
        builder.Property(p => p.WeeklyRate).HasPrecision(18, 2);
        builder.Property(p => p.MonthlyRate).HasPrecision(18, 2);
    }
}
