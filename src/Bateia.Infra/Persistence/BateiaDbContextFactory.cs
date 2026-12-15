using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Bateia.Infra.Persistence;

/// <summary>Used only by "dotnet ef" to build the model. The application never calls it.</summary>
internal sealed class BateiaDbContextFactory : IDesignTimeDbContextFactory<BateiaDbContext>
{
    public BateiaDbContext CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<BateiaDbContext>().UseSqlite("Data Source=:memory:").Options);
}
