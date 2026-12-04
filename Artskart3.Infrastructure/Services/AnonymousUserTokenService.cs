using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using Artskart3.Core.Application.Persistence;
using Artskart3.Core.Application.Services.Interfaces;
using Artskart3.Core.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace Artskart3.Infrastructure.Services;

/// <summary>
/// Anonyme eksport-ID-er ligger i databasen, ikke i et signert token. Et token
/// signert med Data Protection sluttet å virke når nøkkelringen ble byttet ut, og
/// da mistet brukeren eksporthistorikken sin.
/// </summary>
public class AnonymousUserTokenService : IAnonymousUserTokenService
{
    private const int TokenByteCount = 32;

    // Base64url av 32 byte er 43 tegn. Lengre verdier kan ikke være våre.
    private const int MaxTokenLength = 64;

    private readonly IArtsKartDbContext _context;

    public AnonymousUserTokenService(IArtsKartDbContext context)
    {
        _context = context;
    }

    public async Task<string> CreateTokenAsync(CancellationToken cancellationToken = default)
    {
        var token = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(TokenByteCount));

        _context.Set<AnonymousExportSession>().Add(new AnonymousExportSession
        {
            UserId = Guid.NewGuid(),
            TokenHash = Hash(token),
        });
        await _context.SaveChangesAsync(cancellationToken);

        return token;
    }

    public async Task<Guid?> GetUserIdAsync(string? token, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrEmpty(token) || token.Length > MaxTokenLength)
            return null;

        var tokenHash = Hash(token);
        return await _context.Set<AnonymousExportSession>()
            .AsNoTracking()
            .Where(s => s.TokenHash == tokenHash)
            .Select(s => (Guid?)s.UserId)
            .FirstOrDefaultAsync(cancellationToken);
    }

    private static byte[] Hash(string token) => SHA256.HashData(Encoding.UTF8.GetBytes(token));
}

