using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Processor;

public sealed class ReadingsDbContextFactory : IDesignTimeDbContextFactory<ReadingsDbContext>
{
    public ReadingsDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<ReadingsDbContext>()
            .UseNpgsql("Host=localhost;Database=midminus")
            .Options;
        return new ReadingsDbContext(options);
    }
}
