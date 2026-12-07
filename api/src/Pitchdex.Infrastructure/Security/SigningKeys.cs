using System.Collections.Concurrent;
using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.Extensions.DependencyInjection;
using Pitchdex.Infrastructure.Persistence;

namespace Pitchdex.Infrastructure.Security;

/// <summary>A secret for signing links, kept encrypted in the database.</summary>
internal sealed class SigningKey
{
    public required string Name { get; init; }

    /// <summary>The key, encrypted with Data Protection.</summary>
    public required string ProtectedValue { get; init; }

    public DateTimeOffset CreatedAt { get; init; }
}

internal sealed class SigningKeyConfiguration : IEntityTypeConfiguration<SigningKey>
{
    public void Configure(EntityTypeBuilder<SigningKey> builder)
    {
        builder.ToTable("signing_keys");
        builder.HasKey(k => k.Name);
        builder.Property(k => k.Name).HasMaxLength(50);
    }
}

/// <summary>
/// Keys for signing links that must stay short and keep working for years, like the opt-out
/// link in campaign emails. Data Protection's own tokens are too long to show in a plain-text
/// email, so each key is made once, saved encrypted with Data Protection (whose keys live in
/// Parameter Store on AWS), and kept in memory after the first use. Nothing to configure.
/// </summary>
internal sealed class SigningKeys(IServiceScopeFactory scopes, IDataProtectionProvider protection, TimeProvider clock)
{
    private readonly IDataProtector protector = protection.CreateProtector("Pitchdex.SigningKeys.v1");
    private readonly ConcurrentDictionary<string, byte[]> loaded = new();
    private readonly SemaphoreSlim gate = new(1, 1);

    public async ValueTask<byte[]> GetAsync(string name, CancellationToken ct)
    {
        if (loaded.TryGetValue(name, out var key))
        {
            return key;
        }

        await gate.WaitAsync(ct);
        try
        {
            if (!loaded.TryGetValue(name, out key))
            {
                key = await LoadOrCreateAsync(name, ct);
                loaded[name] = key;
            }

            return key;
        }
        finally
        {
            gate.Release();
        }
    }

    private async Task<byte[]> LoadOrCreateAsync(string name, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var saved = await db.Set<SigningKey>().AsNoTracking().FirstOrDefaultAsync(k => k.Name == name, ct);
        if (saved is null)
        {
            // Two containers may start at once: the first insert wins and both read it back.
            var fresh = protector.Protect(Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)));
            await db.Database.ExecuteSqlAsync(
                $"INSERT INTO signing_keys (name, protected_value, created_at) VALUES ({name}, {fresh}, {clock.GetUtcNow()}) ON CONFLICT (name) DO NOTHING",
                ct);
            saved = await db.Set<SigningKey>().AsNoTracking().FirstAsync(k => k.Name == name, ct);
        }

        return Convert.FromBase64String(protector.Unprotect(saved.ProtectedValue));
    }
}
