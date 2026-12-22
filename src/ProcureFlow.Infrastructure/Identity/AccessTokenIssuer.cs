using System.Security.Claims;
using System.Text;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using ProcureFlow.Application.Identity;

namespace ProcureFlow.Infrastructure.Identity;

public sealed class AccessTokenIssuer(AuthSettings settings, TimeProvider clock) : IAccessTokenIssuer
{
    public const string SessionClaim = "sid";

    public static SymmetricSecurityKey Key(AuthSettings settings) => new(Encoding.UTF8.GetBytes(settings.SigningKey));

    public (string Token, DateTimeOffset ExpiresAt) Issue(AppUser user, Guid sessionId)
    {
        var now = clock.GetUtcNow();
        var expires = now.AddMinutes(settings.AccessTokenMinutes);
        var token = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = settings.Issuer,
            Audience = settings.Audience,
            IssuedAt = now.UtcDateTime,
            NotBefore = now.UtcDateTime,
            Expires = expires.UtcDateTime,
            Subject = new ClaimsIdentity([new Claim(JwtRegisteredClaimNames.Sub, user.Id.ToString()), new Claim(SessionClaim, sessionId.ToString()),
                new Claim(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString("N"))]),
            SigningCredentials = new SigningCredentials(Key(settings), SecurityAlgorithms.HmacSha256)
        });
        return (token, expires);
    }
}
