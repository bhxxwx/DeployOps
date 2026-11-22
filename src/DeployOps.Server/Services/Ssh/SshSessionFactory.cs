using System.Text;
using DeployOps.Server.Data.Entities;
using DeployOps.Server.Security;
using Renci.SshNet;

namespace DeployOps.Server.Services.Ssh;

public interface ISshSessionFactory
{
    SshSessionHandle CreateSession(HostEntity host, SecretScrubber? scrubber = null, TimeSpan? timeout = null);
}

public sealed class SshSessionHandle : IDisposable
{
    private readonly HostEntity _host;
    private readonly Renci.SshNet.ConnectionInfo _connectionInfo;
    private readonly List<IDisposable> _disposables;
    private HostKeyMismatchException? _mismatchException;

    public SshSessionHandle(HostEntity host, Renci.SshNet.ConnectionInfo connectionInfo, List<IDisposable> disposables)
    {
        _host = host;
        _connectionInfo = connectionInfo;
        _disposables = disposables;
    }

    public string? ObservedFingerprint { get; private set; }
    public bool FingerprintWasNew { get; private set; }

    public async Task<SshClient> ConnectSshAsync(CancellationToken ct = default)
    {
        var client = new SshClient(_connectionInfo);
        AttachHostKeyHandler(client);
        try
        {
            await client.ConnectAsync(ct);
            if (_mismatchException is not null)
            {
                throw _mismatchException;
            }
            return client;
        }
        catch when (_mismatchException is not null)
        {
            client.Dispose();
            throw _mismatchException;
        }
        catch
        {
            client.Dispose();
            throw;
        }
    }

    public async Task<SftpClient> ConnectSftpAsync(CancellationToken ct = default)
    {
        var client = new SftpClient(_connectionInfo);
        AttachHostKeyHandler(client);
        try
        {
            await client.ConnectAsync(ct);
            if (_mismatchException is not null)
            {
                throw _mismatchException;
            }
            return client;
        }
        catch when (_mismatchException is not null)
        {
            client.Dispose();
            throw _mismatchException;
        }
        catch
        {
            client.Dispose();
            throw;
        }
    }

    private void AttachHostKeyHandler(BaseClient client)
    {
        client.HostKeyReceived += (_, e) =>
        {
            var actual = !string.IsNullOrWhiteSpace(e.FingerPrintSHA256)
                ? e.FingerPrintSHA256
                : Convert.ToHexString(e.FingerPrint);

            ObservedFingerprint = actual;

            if (string.IsNullOrWhiteSpace(_host.HostKeyFingerprint))
            {
                FingerprintWasNew = true;
                e.CanTrust = true;
                return;
            }

            if (string.Equals(_host.HostKeyFingerprint, actual, StringComparison.Ordinal))
            {
                e.CanTrust = true;
                return;
            }

            _mismatchException = new HostKeyMismatchException(_host.Id, _host.Name, _host.HostKeyFingerprint, actual);
            e.CanTrust = false;
        };
    }

    public void Dispose()
    {
        foreach (var item in _disposables)
        {
            item.Dispose();
        }
    }
}

public sealed class SshSessionFactory(ICredentialProtector protector) : ISshSessionFactory
{
    public SshSessionHandle CreateSession(HostEntity host, SecretScrubber? scrubber = null, TimeSpan? timeout = null)
    {
        var disposables = new List<IDisposable>();
        AuthenticationMethod authMethod;

        switch (host.AuthType)
        {
            case HostAuthTypes.Password:
            {
                var password = protector.UnprotectNullable(host.EncryptedPassword) ?? string.Empty;
                scrubber?.Register(password);
                authMethod = new PasswordAuthenticationMethod(host.Username, password);
                break;
            }
            case HostAuthTypes.PrivateKeyText:
            {
                var keyText = protector.UnprotectNullable(host.EncryptedPrivateKey);
                if (string.IsNullOrWhiteSpace(keyText))
                {
                    throw new DeployOpsException("MISSING_PRIVATE_KEY", $"服务器 [{host.Name}] 未配置 SSH 私钥文本。");
                }
                scrubber?.Register(keyText);
                var passphrase = protector.UnprotectNullable(host.EncryptedPassphrase);
                scrubber?.Register(passphrase);

                var stream = new MemoryStream(Encoding.UTF8.GetBytes(keyText));
                disposables.Add(stream);
                var keyFile = string.IsNullOrEmpty(passphrase)
                    ? new PrivateKeyFile(stream)
                    : new PrivateKeyFile(stream, passphrase);
                disposables.Add(keyFile);
                authMethod = new PrivateKeyAuthenticationMethod(host.Username, keyFile);
                break;
            }
            case HostAuthTypes.PrivateKeyFile:
            {
                if (string.IsNullOrWhiteSpace(host.PrivateKeyPath) || !File.Exists(host.PrivateKeyPath))
                {
                    throw new DeployOpsException("MISSING_KEY_FILE", $"服务器 [{host.Name}] 私钥文件不存在: {host.PrivateKeyPath}");
                }
                var passphrase = protector.UnprotectNullable(host.EncryptedPassphrase);
                scrubber?.Register(passphrase);

                var keyFile = string.IsNullOrEmpty(passphrase)
                    ? new PrivateKeyFile(host.PrivateKeyPath)
                    : new PrivateKeyFile(host.PrivateKeyPath, passphrase);
                disposables.Add(keyFile);
                authMethod = new PrivateKeyAuthenticationMethod(host.Username, keyFile);
                break;
            }
            default:
                throw new DeployOpsException("UNSUPPORTED_AUTH_TYPE", $"不支持的认证方式: {host.AuthType}");
        }

        var connInfo = new Renci.SshNet.ConnectionInfo(host.Address, host.Port, host.Username, authMethod)
        {
            Timeout = timeout ?? TimeSpan.FromSeconds(15),
        };

        return new SshSessionHandle(host, connInfo, disposables);
    }
}
