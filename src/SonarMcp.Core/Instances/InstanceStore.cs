using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using SonarMcp.Core.Infrastructure;

namespace SonarMcp.Core.Instances;

/// <summary>
/// Reads and writes instances.json and the encrypted tokens. Re-reads the file when it changed
/// (the Manager edits it while servers run).
/// </summary>
public sealed class InstanceStore
{
    public const string TokenVariablePrefix = "SONARMCP_TOKEN_";

    private readonly object _gate = new();
    private readonly ISecretProtector _protector;
    private InstanceFile _cache = new();
    private (DateTime, long)? _stamp;

    public InstanceStore(AppPaths paths, ISecretProtector protector)
    {
        Paths = paths;
        _protector = protector;
    }

    public AppPaths Paths { get; }

    private string MutexName => $@"Local\SonarMcp-instances-{Paths.RootHash}";

    public IReadOnlyList<Instance> GetAll()
    {
        lock (_gate)
        {
            var fi = new FileInfo(Paths.InstancesFile);
            (DateTime, long)? stamp = fi.Exists ? (fi.LastWriteTimeUtc, fi.Length) : null;
            if (stamp != _stamp)
            {
                _cache = Read();
                _stamp = stamp;
            }

            return _cache.Instances.Select(i => i.Clone()).ToList();
        }
    }

    /// <summary>Finds an instance by name (case-insensitive); without a name the default or the only one.</summary>
    public Instance? Find(string? name)
    {
        var all = GetAll();
        if (string.IsNullOrWhiteSpace(name))
        {
            return all.FirstOrDefault(i => i.IsDefault) ?? (all.Count == 1 ? all[0] : null);
        }

        return all.FirstOrDefault(i => string.Equals(i.Name, name.Trim(), StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Adds or replaces an instance (matched by ID); stores the token when given.</summary>
    public void Save(Instance instance, string? token)
    {
        Validate(instance);
        Mutate(file =>
        {
            if (file.Instances.Any(i => i.Id != instance.Id && string.Equals(i.Name, instance.Name, StringComparison.OrdinalIgnoreCase)))
            {
                throw new ConfigurationException($"An instance named “{instance.Name}” already exists.");
            }

            file.Instances.RemoveAll(i => i.Id == instance.Id);
            if (instance.IsDefault)
            {
                file.Instances.ForEach(i => i.IsDefault = false);
            }

            file.Instances.Add(instance.Clone());
        });

        if (token is not null)
        {
            SetToken(instance, token);
        }
    }

    public void Update(string id, Action<Instance> change) => Mutate(file =>
    {
        var i = file.Instances.FirstOrDefault(x => x.Id == id) ?? throw new ConfigurationException($"Instance {id} not found.");
        change(i);
    });

    public bool Remove(string name)
    {
        var found = Find(name);
        if (found is null)
        {
            return false;
        }

        Mutate(file => file.Instances.RemoveAll(i => i.Id == found.Id));
        var secret = Paths.SecretFile(found.Id);
        if (File.Exists(secret))
        {
            File.Delete(secret);
        }

        return true;
    }

    public void SetToken(Instance instance, string token)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            throw new ConfigurationException("Token is empty.");
        }

        Paths.EnsureCreated();
        var blob = _protector.Protect(Encoding.UTF8.GetBytes(token.Trim()));
        FileUtil.WriteAllBytesAtomic(Paths.SecretFile(instance.Id), blob);
    }

    public bool HasToken(Instance instance) =>
        File.Exists(Paths.SecretFile(instance.Id)) || EnvironmentToken(instance) is not null;

    /// <summary>The decrypted token; falls back to SONARMCP_TOKEN_&lt;NAME&gt; (CI, containers).</summary>
    /// <exception cref="SecretUnreadableException">No token stored or it cannot be decrypted.</exception>
    public string GetToken(Instance instance)
    {
        var file = Paths.SecretFile(instance.Id);
        if (File.Exists(file))
        {
            try
            {
                return Encoding.UTF8.GetString(_protector.Unprotect(File.ReadAllBytes(file)));
            }
            catch (CryptographicException ex)
            {
                return EnvironmentToken(instance) ?? throw new SecretUnreadableException(instance.Name, ex);
            }
        }

        return EnvironmentToken(instance) ?? throw new SecretUnreadableException(instance.Name);
    }

    public static string TokenVariable(Instance instance) =>
        TokenVariablePrefix + new string(instance.Name.ToUpperInvariant().Select(c => char.IsAsciiLetterOrDigit(c) ? c : '_').ToArray());

    private static string? EnvironmentToken(Instance instance) =>
        Environment.GetEnvironmentVariable(TokenVariable(instance)) is { Length: > 0 } t ? t.Trim() : null;

    private static void Validate(Instance instance)
    {
        if (string.IsNullOrWhiteSpace(instance.Name) || instance.Name.Any(c => !(char.IsAsciiLetterOrDigit(c) || c is '-' or '_')))
        {
            throw new ConfigurationException("Instance name: letters, digits, “-” and “_” only, e.g. PROD.");
        }

        if (!Uri.TryCreate(instance.Url, UriKind.Absolute, out var uri) || uri.Scheme is not ("https" or "http"))
        {
            throw new ConfigurationException($"“{instance.Url}” is not a valid URL – e.g. https://sonar.example.local");
        }

        if (uri.Scheme == "http" && !instance.AllowHttp)
        {
            throw new ConfigurationException("Plain HTTP sends the token unencrypted – confirm it explicitly for this instance (--allow-http).");
        }

        instance.Url = uri.GetLeftPart(UriPartial.Path).TrimEnd('/');
    }

    private void Mutate(Action<InstanceFile> change)
    {
        FileUtil.WithMutex(MutexName, () =>
        {
            lock (_gate)
            {
                var file = Read();
                change(file);
                Paths.EnsureCreated();
                FileUtil.WriteAllTextAtomic(Paths.InstancesFile, JsonSerializer.Serialize(file, Json.File));
                _stamp = null;
            }
        });
    }

    private InstanceFile Read()
    {
        if (!File.Exists(Paths.InstancesFile))
        {
            return new InstanceFile();
        }

        try
        {
            return JsonSerializer.Deserialize<InstanceFile>(File.ReadAllText(Paths.InstancesFile), Json.File) ?? new InstanceFile();
        }
        catch (JsonException ex)
        {
            throw new ConfigurationException($"instances.json is invalid: {ex.Message}", ex);
        }
    }
}
