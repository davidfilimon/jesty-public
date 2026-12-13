using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Jesty.Music.Api.Infrastructure;

namespace Jesty.Music.Api.Infrastructure.Data;

public sealed class DesignTimeMusicDbContextFactory : IDesignTimeDbContextFactory<MusicDbContext>
{
    public MusicDbContext CreateDbContext(string[] args)
    {
        var connectionString = Environment.GetEnvironmentVariable("ConnectionStrings__Default")
            ?? "Host=localhost;Database=jesty";
        var options = new DbContextOptionsBuilder<MusicDbContext>()
            .UseNpgsql(connectionString)
            .Options;
        return new MusicDbContext(options);
    }
}
