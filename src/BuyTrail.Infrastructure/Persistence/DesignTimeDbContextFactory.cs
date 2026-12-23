using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace BuyTrail.Infrastructure.Persistence;

/// <summary>Lets the EF tools build migrations without starting the API.</summary>
public sealed class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<AppDbContext>
{
    public AppDbContext CreateDbContext(string[] args) => new(new DbContextOptionsBuilder<AppDbContext>()
        .UseSqlServer(Environment.GetEnvironmentVariable("ConnectionStrings__BuyTrail")
            ?? @"Server=(localdb)\MSSQLLocalDB;Database=BuyTrail;Trusted_Connection=True;TrustServerCertificate=True", DependencyInjection.Configure)
        .Options);
}
