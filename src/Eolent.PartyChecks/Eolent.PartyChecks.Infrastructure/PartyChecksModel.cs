using System;
using Eolent.Kernel.Data;
using Eolent.PartyChecks.Domain;
using Microsoft.EntityFrameworkCore;

namespace Eolent.PartyChecks.Infrastructure;

/// <summary>The tables of the module (ERD section 3). The application's migrations create them from the combined model (modules ship no migrations).</summary>
public sealed class PartyChecksModel : IModuleModel
{
    /// <inheritdoc />
    public void Configure(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.Entity<PartyCheck>(check =>
        {
            // Double quotes: the quoting both PostgreSQL and SQL Server understand.
            check.ToTable("partychecks_check", static table =>
            {
                table.HasCheckConstraint("CK_partychecks_check_provider", "\"Provider\" IN ('vies', 'ares')");
                table.HasCheckConstraint("CK_partychecks_check_result", "\"Result\" IN ('valid', 'invalid', 'unavailable')");
            });
            check.HasKey(static c => c.Id);
            check.Property(static c => c.Id).ValueGeneratedNever();
            check.Property(static c => c.Provider).HasMaxLength(10).IsRequired();
            check.Property(static c => c.Number).HasMaxLength(50);
            check.Property(static c => c.Result).HasMaxLength(12).IsRequired();
            check.Property(static c => c.RegisterName).HasMaxLength(500);
            check.Property(static c => c.RegisterAddress).HasMaxLength(1000);
            check.Property(static c => c.Error).HasMaxLength(200);
            check.HasIndex(static c => new { c.TenantId, c.CompanyId, c.Provider, c.CheckedAt });
            check.HasIndex(static c => new { c.TenantId, c.Result, c.CheckedAt });
        });
    }
}
