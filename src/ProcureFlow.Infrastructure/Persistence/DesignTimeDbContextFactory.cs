using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace ProcureFlow.Infrastructure.Persistence;

/// <summary>Lets the EF tools build migrations without starting the API.</summary>
public sealed class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<AppDbContext>
{
    public AppDbContext CreateDbContext(string[] args) => new(new DbContextOptionsBuilder<AppDbContext>()
        .UseSqlServer(Environment.GetEnvironmentVariable("ConnectionStrings__ProcureFlow")
            ?? @"Server=(localdb)\MSSQLLocalDB;Database=ProcureFlow;Trusted_Connection=True;TrustServerCertificate=True", DependencyInjection.Configure)
        .Options);
}
