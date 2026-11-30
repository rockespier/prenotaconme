using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PrenotaConMe.Modules.Finance.Domain;
using PrenotaConMe.Modules.Staff.Domain;

namespace PrenotaConMe.Modules.Finance.Persistence;

internal sealed class StaffCompensationConfiguration : IEntityTypeConfiguration<StaffCompensation>
{
    public void Configure(EntityTypeBuilder<StaffCompensation> builder)
    {
        builder.ToTable("staff_compensations");
        builder.Property(c => c.Kind).HasConversion<string>().HasMaxLength(20);
        builder.Property(c => c.Bonus).HasConversion<string>().HasMaxLength(20);
        builder.Property(c => c.Percent).HasPrecision(5, 2);
        builder.Property(c => c.Amount).HasPrecision(12, 2);
        builder.Property(c => c.BonusValue).HasPrecision(12, 2);
        builder.HasIndex(c => new { c.StaffMemberId, c.From }).IsUnique();
        builder.HasOne<StaffMember>().WithMany().HasForeignKey(c => c.StaffMemberId).OnDelete(DeleteBehavior.Cascade);
    }
}
