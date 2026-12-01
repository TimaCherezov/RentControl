using Main.Model.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Main.Model.Configurations;

public class WorkerTaskStateConfiguration : IEntityTypeConfiguration<WorkerTaskState>
{
    public void Configure(EntityTypeBuilder<WorkerTaskState> builder)
    {
        builder.HasKey(state => new { state.TaskName, state.EntityId });
        builder.Property(state => state.TaskName).HasMaxLength(100);
        builder.Property(state => state.Status).HasConversion<string>();
        builder.Property(state => state.LastError).HasMaxLength(2000);
        builder.HasIndex(state => state.LeaseExpiresAt);
    }
}
