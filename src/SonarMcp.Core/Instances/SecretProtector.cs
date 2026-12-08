using System.Runtime.Versioning;
using System.Security.Cryptography;

namespace SonarMcp.Core.Instances;

public interface ISecretProtector
{
    byte[] Protect(byte[] plain);

    /// <exception cref="CryptographicException">The blob cannot be decrypted (other user, damaged).</exception>
    byte[] Unprotect(byte[] blob);
}

/// <summary>Windows DPAPI, CurrentUser scope: only the same Windows account can decrypt.</summary>
[SupportedOSPlatform("windows")]
public sealed class DpapiSecretProtector : ISecretProtector
{
    private static readonly byte[] Entropy = "SonarMcp.v1.Token"u8.ToArray();

    public byte[] Protect(byte[] plain) => ProtectedData.Protect(plain, Entropy, DataProtectionScope.CurrentUser);

    public byte[] Unprotect(byte[] blob) => ProtectedData.Unprotect(blob, Entropy, DataProtectionScope.CurrentUser);
}

/// <summary>
/// Used where DPAPI does not exist (Linux CI, integration tests in a container): stores nothing,
/// tokens come only from the environment variable SONARMCP_TOKEN_&lt;INSTANCE&gt;.
/// </summary>
public sealed class EnvironmentOnlyProtector : ISecretProtector
{
    public const string Message = "Storing tokens needs Windows (DPAPI). Set SONARMCP_TOKEN_<INSTANCE> instead.";

    public byte[] Protect(byte[] plain) => throw new PlatformNotSupportedException(Message);

    public byte[] Unprotect(byte[] blob) => throw new CryptographicException(Message);
}

public static class SecretProtectors
{
    /// <summary>DPAPI on Windows; elsewhere only environment tokens are possible.</summary>
    public static ISecretProtector CreateDefault() =>
        OperatingSystem.IsWindows() ? new DpapiSecretProtector() : new EnvironmentOnlyProtector();
}

public sealed class SecretUnreadableException(string instance, Exception? inner = null)
    : Exception($"Token for instance {instance} missing or not readable – set it in SonarQube MCP Manager (or: sonar-mcp instance set-token {instance})", inner)
{
    public const string ShortText = "token missing";
}
