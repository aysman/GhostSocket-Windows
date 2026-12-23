using System.IO;
using System.Text;
using GhostSocket.Core;
using Xunit;

namespace GhostSocket.Tests;

public class TerminalLogFilterStreamTests
{
    [Fact]
    public void RedactsKeyValueSecrets()
    {
        using var ms = new MemoryStream();
        using (var filter = new TerminalLogFilterStream(ms, Encoding.UTF8, leaveOpen: true))
        {
            var input = Encoding.UTF8.GetBytes("login password=SuperSecret123&token=abcXYZ\n");
            filter.Write(input, 0, input.Length);
        }

        var output = Encoding.UTF8.GetString(ms.ToArray());
        Assert.DoesNotContain("SuperSecret123", output);
        Assert.DoesNotContain("abcXYZ", output);
        Assert.Contains("password=[REDACTED]", output);
        Assert.Contains("token=[REDACTED]", output);
    }

    [Fact]
    public void RedactsLineAfterPasswordPrompt()
    {
        using var ms = new MemoryStream();
        using (var filter = new TerminalLogFilterStream(ms, Encoding.UTF8, leaveOpen: true))
        {
            var prompt = Encoding.UTF8.GetBytes("admin@router Password: ");
            var secret = Encoding.UTF8.GetBytes("MyHiddenPass!\r\n");
            var next = Encoding.UTF8.GetBytes("router#\n");
            filter.Write(prompt, 0, prompt.Length);
            filter.Write(secret, 0, secret.Length);
            filter.Write(next, 0, next.Length);
        }

        var output = Encoding.UTF8.GetString(ms.ToArray());
        Assert.DoesNotContain("MyHiddenPass!", output);
        Assert.Contains("[REDACTED]", output);
        Assert.Contains("router#", output);
    }
}