using System;
using Eolent.Kernel.Data;
using Microsoft.EntityFrameworkCore;

namespace Eolent.PartyChecks.Infrastructure;

/// <summary>The tables of the module (ERD section 3). The application's migrations create them from the combined model (modules ship no migrations).</summary>
public sealed class PartyChecksModel : IModuleModel
{
    /// <inheritdoc />
    public void Configure(ModelBuilder modelBuilder) => ArgumentNullException.ThrowIfNull(modelBuilder);
}
