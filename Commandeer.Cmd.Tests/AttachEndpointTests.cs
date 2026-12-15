using System.IO.Pipes;
using System.Reflection;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using Commandeer.Cmd.Attach;
using Commandeer.Console;

namespace Commandeer.Cmd.Tests;

/// <summary>
/// Where the attach pipe is and who may open it (design D30): the Windows pipe name and ACL, the Linux socket path and
/// modes. The tests of one system are skipped by platform on the other (D33).
/// </summary>
public class AttachEndpointTests
{
    private string _appName = null!;
    private string _runtime = null!;

    [SetUp]
    public void SetUp()
    {
        _appName = "attach-endpoint-tests-" + Guid.NewGuid().ToString("N")[..12];

        // a runtime folder of the test's own on Linux (short, for the socket path's limit), created by no one yet
        _runtime = Path.Combine(Path.GetTempPath(), "cmdr-" + Guid.NewGuid().ToString("N")[..8]);
    }

    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(_runtime))
            Directory.Delete(_runtime, recursive: true);
    }

    private async Task<ICommandSession> BuildAttachedAsync(string? runtimeDirectory = null)
    {
        var app = CommandeerApp.CreateBuilder([]);
        app.EnableAttach(o => o.AppName = _appName);
        if (runtimeDirectory is not null)
            AttachExtensions.SetupOf(app).Listen = (name, pid) => AttachEndpoint.Listen(name, pid, null, runtimeDirectory);
        return await app.BuildSessionAsync(typeof(AttachEndpointTests).Assembly);
    }

    private const UnixFileMode Private = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;

    private const UnixFileMode Shared = Private | UnixFileMode.GroupRead | UnixFileMode.GroupExecute;

    // the uid as the kernel reports it, independent of the code under test
    private static uint UserIdFromProc() =>
        uint.Parse(File.ReadLines("/proc/self/status").First(line => line.StartsWith("Uid:", StringComparison.Ordinal))
            .Split((char[])['\t', ' '], StringSplitOptions.RemoveEmptyEntries)[1]);

    // R11, design D35: the client's trust in a pipe, given its server process and owner, on every job; owners are SID
    // values on Windows and uids on Linux, both compared as text
    [TestCase(42, "own", null, true, TestName = "Trust_decision(own account, no app account)")]
    [TestCase(42, "own", "app", true, TestName = "Trust_decision(own account, with an app account)")]
    [TestCase(42, "app", "app", true, TestName = "Trust_decision(app account, given)")]
    [TestCase(42, "app", null, false, TestName = "Trust_decision(app account, not given)")]
    [TestCase(42, "third", "app", false, TestName = "Trust_decision(third account, with an app account)")]
    [TestCase(42, "third", null, false, TestName = "Trust_decision(third account, no app account)")]
    [TestCase(43, "app", "app", false, TestName = "Trust_decision(app account, squatter's pid)")]
    [TestCase(43, "own", null, false, TestName = "Trust_decision(own account, squatter's pid)")]
    public void Trust_decision(int serverProcessId, string owner, string? appAccount, bool trusted)
    {
        Assert.That(AttachEndpoint.IsTrusted(serverProcessId, owner, processId: 42, ownAccount: "own", appAccount: appAccount),
            Is.EqualTo(trusted));
    }

    [Test]
    public void Name_follows_app_name_and_pid()
    {
        var plain = CommandeerApp.CreateBuilder([]);
        plain.EnableAttach();
        var named = CommandeerApp.CreateBuilder([]);
        named.EnableAttach(o => o.AppName = "orders");

        var defaultName = AttachExtensions.SetupOf(plain).Options.AppName;
        var givenName = AttachExtensions.SetupOf(named).Options.AppName;
        var pid = Environment.ProcessId;

        Assert.That(defaultName, Is.EqualTo(Assembly.GetEntryAssembly()!.GetName().Name));

        if (OperatingSystem.IsWindows())
        {
            Assert.Multiple(() =>
            {
                Assert.That(AttachEndpoint.Describe(defaultName, pid), Is.EqualTo($"commandeer.{defaultName}.{pid}"));
                Assert.That(AttachEndpoint.Describe(givenName, pid), Is.EqualTo($"commandeer.orders.{pid}"));
            });
            return;
        }

        var uid = UserIdFromProc();
        Assert.Multiple(() =>
        {
            Assert.That(AttachEndpoint.SocketPath(givenName, pid, "/run/user/1000", uid),
                Is.EqualTo($"/run/user/1000/commandeer/orders.{pid}.sock"));
            Assert.That(AttachEndpoint.SocketPath(givenName, pid, null, uid), Is.EqualTo($"/tmp/commandeer-{uid}/orders.{pid}.sock"));
            Assert.That(AttachEndpoint.SocketPath(givenName, pid, "", uid), Is.EqualTo($"/tmp/commandeer-{uid}/orders.{pid}.sock"));
            Assert.That(AttachEndpoint.Describe(givenName, pid),
                Is.EqualTo(AttachEndpoint.SocketPath(givenName, pid, Environment.GetEnvironmentVariable("XDG_RUNTIME_DIR"), uid)));
        });
    }

    [Test]
    [Platform("Win")]
    [SupportedOSPlatform("windows")]
    public async Task Pipe_denies_network()
    {
        await using var session = await BuildAttachedAsync();

        // read by a client, as anyone the ACL admits could (generic read includes reading the security)
        await using var pipe = new NamedPipeClientStream(".", AttachEndpoint.PipeName(_appName, Environment.ProcessId),
            PipeDirection.InOut, PipeOptions.Asynchronous);
        await pipe.ConnectAsync(5000);

        var rules = pipe.GetAccessControl().GetAccessRules(true, true, typeof(SecurityIdentifier))
            .Cast<PipeAccessRule>()
            .ToList();
        using var identity = WindowsIdentity.GetCurrent();

        var allowed = rules.Where(r => r.AccessControlType == AccessControlType.Allow).ToList();
        var denied = rules.Where(r => r.AccessControlType == AccessControlType.Deny).ToList();

        Assert.Multiple(() =>
        {
            Assert.That(allowed.Select(r => r.IdentityReference), Is.EqualTo(new[] { identity.User }), "only the user is admitted");
            Assert.That(allowed.Single().PipeAccessRights & PipeAccessRights.FullControl, Is.EqualTo(PipeAccessRights.FullControl));
            Assert.That(denied.Select(r => r.IdentityReference.Value), Is.EqualTo(new[] { "S-1-5-2" }), "NETWORK is denied");
            Assert.That(denied.Single().PipeAccessRights & PipeAccessRights.FullControl, Is.EqualTo(PipeAccessRights.FullControl));
            Assert.That(pipe.GetAccessControl().GetOwner(typeof(SecurityIdentifier)), Is.EqualTo(identity.User),
                "owned by the user, which the -r client checks");
        });
    }

    [Test]
    [Platform("Linux")]
    [UnsupportedOSPlatform("windows")]
    public async Task Linux_socket_is_private_to_the_user()
    {
        // on a runtime folder of its own: an earlier test's shared folder is never tightened, so it would not count (D34)
        await using var session = await BuildAttachedAsync(_runtime);

        var path = AttachEndpoint.SocketPath(_appName, Environment.ProcessId, _runtime, UserIdFromProc());
        var folder = Path.GetDirectoryName(path)!;

        Assert.Multiple(() =>
        {
            Assert.That(File.GetUnixFileMode(folder), Is.EqualTo(Private), "folder 0700");
            Assert.That(File.GetUnixFileMode(path), Is.EqualTo(UnixFileMode.UserRead | UnixFileMode.UserWrite), "socket 0600");
        });
    }

    [Test]
    [Platform("Linux")]
    [UnsupportedOSPlatform("windows")]
    public async Task Later_app_leaves_the_folders_mode_alone()
    {
        // the folder an app with an operators group made before
        var folder = Path.Combine(_runtime, "commandeer");
        Directory.CreateDirectory(folder);
        File.SetUnixFileMode(folder, Shared);

        await using var session = await BuildAttachedAsync(_runtime);
        var path = AttachEndpoint.SocketPath(_appName, Environment.ProcessId, _runtime, UserIdFromProc());

        Assert.Multiple(() =>
        {
            Assert.That(File.GetUnixFileMode(folder), Is.EqualTo(Shared), "the folder stays 0750: never tightened");
            Assert.That(File.GetUnixFileMode(path), Is.EqualTo(UnixFileMode.UserRead | UnixFileMode.UserWrite), "socket 0600");
        });
    }

    [Test]
    [Platform("Win")]
    [SupportedOSPlatform("windows")]
    public async Task Client_that_breaks_off_while_connecting_does_not_block_the_next()
    {
        var patience = TimeSpan.FromSeconds(10);
        var name = AttachEndpoint.PipeName(_appName, Environment.ProcessId);
        await using var listener = AttachEndpoint.Listen(_appName, Environment.ProcessId);

        // connected and gone before the server waits on that instance, so waiting on it fails
        await using (var gone = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous))
            await gone.ConnectAsync(5000);

        IOException? broken = null;
        try
        {
            await (await listener.AcceptAsync(CancellationToken.None).WaitAsync(patience)).DisposeAsync();
        }
        catch (IOException ex)
        {
            broken = ex;
        }

        await using var client = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous);
        var connecting = client.ConnectAsync(5000);
        await using var accepted = await listener.AcceptAsync(CancellationToken.None).WaitAsync(patience);
        await connecting.WaitAsync(patience);

        // the pipe has no buffer: a write completes once the client reads, so the read starts first
        var reading = new StreamReader(client).ReadLineAsync();
        await accepted.WriteAsync("ok\n"u8.ToArray()).AsTask().WaitAsync(patience);
        var reply = await reading.WaitAsync(patience);

        Assert.Multiple(() =>
        {
            Assert.That(broken, Is.Not.Null, "the first wait saw the client that broke off");
            Assert.That(reply, Is.EqualTo("ok"), "the next client is accepted and answered");
        });
    }

    [Test]
    public void Too_long_socket_path_names_the_path()
    {
        var longName = AttachEndpoint.SocketPath(new string('a', 120), 4321, "/run/user/1000", 1000);
        var longFolder = AttachEndpoint.SocketPath("orders", 4321, "/home/someone/" + new string('r', 100), 1000);
        var wide = "/" + new string('\u00e9', 54);
        var atLimit = "/" + new string('a', 106);
        var overLimit = "/" + new string('a', 107);

        Assert.Multiple(() =>
        {
            foreach (var path in new[] { longName, longFolder, wide, overLimit })
            {
                var error = Assert.Throws<IOException>(() => AttachEndpoint.CheckSocketPath(path), path);
                Assert.That(error!.Message, Does.Contain(path));
                Assert.That(error.Message, Does.Contain("too long"));
                Assert.That(error.Message, Does.Contain("AppName"));
            }

            Assert.That(() => AttachEndpoint.CheckSocketPath(atLimit), Throws.Nothing, "107 bytes fit");
            Assert.That(() => AttachEndpoint.CheckSocketPath("/run/user/1000/commandeer/orders.4321.sock"), Throws.Nothing);
        });
    }

    [Test]
    [Platform("Linux")]
    [UnsupportedOSPlatform("windows")]
    public void Linux_too_long_socket_path_fails_before_bind()
    {
        var name = _appName + new string('a', 120);
        var app = CommandeerApp.CreateBuilder([]);
        app.EnableAttach(o => o.AppName = name);
        var path = AttachEndpoint.Describe(name, Environment.ProcessId);

        var error = Assert.ThrowsAsync<IOException>(() => app.BuildSessionAsync(typeof(AttachEndpointTests).Assembly));

        Assert.Multiple(() =>
        {
            Assert.That(error!.Message, Does.Contain(path));
            Assert.That(error.Message, Does.Contain("too long"));
            Assert.That(File.Exists(path), Is.False);
        });
    }
}
