using Freight.Api.Modules.Accounts;

namespace Freight.Api.Tests.Accounts;

public class SeedAdminPasswordTests
{
    [Fact]
    public void GeneratedPasswords_AlwaysMeetIdentityRules()
    {
        // Identity's defaults plus our length rule: 12+ chars, upper, lower, digit, non-alphanumeric.
        for (var i = 0; i < 2000; i++)
        {
            var p = SeedAdminCommand.GeneratePassword();
            Assert.True(p.Length >= 12, p);
            Assert.Contains(p, char.IsUpper);
            Assert.Contains(p, char.IsLower);
            Assert.Contains(p, char.IsDigit);
            Assert.Contains(p, c => !char.IsLetterOrDigit(c));
            Assert.DoesNotContain(p, char.IsWhiteSpace);
        }
    }
}
