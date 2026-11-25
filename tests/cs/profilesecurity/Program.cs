using System.Globalization;
using System.Net;
using System.Reflection;
using System.Security.Claims;
using System.Text.Json;
using Jellyfin.Profiles.Auth;
using Jellyfin.Profiles.Configuration;
using Jellyfin.Profiles.Controllers;
using Jellyfin.Profiles.Models;
using Jellyfin.Database.Implementations.Entities;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Common.Net;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Session;
using MediaBrowser.Model.Dto;
using MediaBrowser.Model.Serialization;
using MediaBrowser.Model.Configuration;
using MediaBrowser.Model.Users;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

var failed = new List<string>();
var passed = 0;
void Check(string name, bool condition)
{
    if (condition) { passed++; Console.WriteLine("PASS " + name); }
    else { failed.Add(name); Console.WriteLine("FAIL " + name); }
}

var hash = PinHasher.Hash("0421");
Check("normal PIN hashes verify", PinHasher.Verify("0421", hash) == PinHasher.PinResult.Match);
Check("incorrect PIN is rejected", PinHasher.Verify("0422", hash) == PinHasher.PinResult.NoMatch);
Check("untrusted log fields cannot forge a line", LogValue.Clean("TV\r\n[INF] fake\u2028line") == "TV  [INF] fake line");
Check("log fields have a size bound", LogValue.Clean(new string('x', 10000)).Length == 256);
foreach (var malformed in new[] {
    "pbkdf2.sha256$1$$", "pbkdf2.sha256$+150000$AAAAAAAAAAA=$AAAAAAAAAAAAAAAAAAAAAA==",
    "pbkdf2.sha256$10000001$AAAAAAAAAAA=$AAAAAAAAAAAAAAAAAAAAAA==",
    "pbkdf2.sha256$1$AA==$AA==", "pbkdf2.sha256$1$!$!",
    "pbkdf2.sha256$1$AAAAAAAAAAA=$" + new string('A', 1000)
}) {
    try { Check("malformed hash fails closed", PinHasher.Verify("0421", malformed) == PinHasher.PinResult.MalformedHash); }
    catch { Check("malformed hash must not throw", false); }
}

var controller = new TestController();
var user = Guid.NewGuid();
var mapping = new ProfileMapping { ProfileUserId = user, MasterUserId = user, PinHash = hash };
var config = new PluginConfiguration { Mappings = new List<ProfileMapping> { mapping } };
// Alternate the actual management and web gates, then try the client allowance.
// The former implementation gave these three paths three separate budgets.
for (var i = 0; i < 5; i++) {
    if (i % 2 == 0) controller.Master("0000", mapping, config);
    else controller.Web(user, "ip-" + i);
}
Check("all PIN entry points share five attempts", !PinAttemptBudget.TryBegin(user));
Check("the web path is limited too", controller.Web(user, "another-ip") is ObjectResult { StatusCode: 429 });
Check("another account has its own allowance", PinAttemptBudget.TryBegin(Guid.NewGuid()));
Check("a missing account is never a PIN-budget key", !PinAttemptBudget.TryBegin(Guid.Empty));

var folderA = Guid.NewGuid();
var folderB = Guid.NewGuid();
var inheritedOwner = new UserPolicy { MaxParentalRating = 6, EnableAllFolders = false,
    EnabledFolders = new[] { folderA }, AllowedTags = new[] { "family" }, EnableContentDownloading = false, EnableRemoteAccess = false };
var inheritedProfile = new UserPolicy { MaxParentalRating = 14, EnableAllFolders = true,
    EnableContentDownloading = true, EnableRemoteAccess = true, IsAdministrator = true, RemoteClientBitrateLimit = 100 };
var inheritedMapping = new ProfileMapping { ProfileUserId = Guid.NewGuid(), MasterUserId = Guid.NewGuid(),
    EnabledFolders = new List<Guid> { folderA, folderB }, AllowedTags = new List<string> { "kids" } };
var unchangedOwner = JsonSerializer.Serialize(inheritedOwner);
ProfilePolicySafety.Restrict(inheritedOwner, inheritedProfile, inheritedMapping, new[] { folderA, folderB });
Check("native sign-in takes the stricter parental rating", inheritedProfile.MaxParentalRating == 6);
Check("native sign-in cannot retain revoked parent libraries", inheritedProfile.EnabledFolders.SequenceEqual(new[] { folderA }) && !inheritedProfile.EnableAllFolders);
Check("native sign-in cannot retain parent-forbidden downloads or remote access", !inheritedProfile.EnableContentDownloading && !inheritedProfile.EnableRemoteAccess);
Check("native profiles cannot retain administrator permission", !inheritedProfile.IsAdministrator);
Check("the profile's stricter bitrate survives", inheritedProfile.RemoteClientBitrateLimit == 100);
Check("disjoint tags on a native profile remain restricted", inheritedProfile.AllowedTags.Length > 0 && !inheritedProfile.AllowedTags.Contains("family"));
Check("synchronizing a profile does not mutate its owner", JsonSerializer.Serialize(inheritedOwner) == unchangedOwner);
var mainBefore = JsonSerializer.Serialize(inheritedOwner);
ProfilePolicySafety.Restrict(inheritedProfile, inheritedOwner, new ProfileMapping { ProfileUserId = user, MasterUserId = user }, new[] { folderA, folderB });
Check("main accounts never inherit profile policy", JsonSerializer.Serialize(inheritedOwner) == mainBefore);
var deviceConfig = new PluginConfiguration();
for (var i = 0; i < DeviceRegistry.MaxDevicesPerHousehold; i++)
    DeviceRegistry.Record(deviceConfig, "device-" + i, "test", "test", user, DateTime.UtcNow, null);
Check("device records have a household size bound", !DeviceRegistry.Record(deviceConfig, "overflow", "test", "test", user, DateTime.UtcNow, null));
Check("a full registry can still update an existing device", DeviceRegistry.Record(deviceConfig, "device-0", "test", "test", user, DateTime.UtcNow.AddHours(2), null));
Check("oversized device ids are refused", !DeviceRegistry.Record(new PluginConfiguration(), new string('x', 1025), "test", "test", user, DateTime.UtcNow, null));

// Rejected short-window requests must not consume the rest of the daily budget.
var rl = typeof(ProfilesController).Assembly.GetType("Jellyfin.Profiles.Controllers.RateLimiter", true)!;
var attempts = rl.GetField("ClientPinDaily", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
var entries = rl.GetField("_attempts", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(attempts)!;
var indexer = entries.GetType().GetProperty("Item")!;
var daily = (List<DateTime>)indexer.GetValue(entries, new object[] { user.ToString("N") })!;
Check("daily count includes only admitted attempts", daily.Count == 5);
for (var i = 0; i < 30; i++) PinAttemptBudget.TryBegin(user);
Check("refused traffic does not exhaust the daily count", daily.Count == 5);
PinAttemptBudget.Verified(user);
Check("a verified PIN resets the shared allowance", PinAttemptBudget.TryBegin(user));

var request = JsonSerializer.Deserialize<UpdateProfileRequest>("{}")!;
Check("omitted rating is distinguishable from clearing it", !request.HasMaxParentalRating);
Check("omitted libraries are distinguishable from inheritance", !request.HasEnabledFolders);
request = JsonSerializer.Deserialize<UpdateProfileRequest>("{\"MaxParentalRating\":null,\"EnabledFolders\":null}")!;
Check("explicit null rating is present", request.HasMaxParentalRating);
Check("explicit library inheritance is present", request.HasEnabledFolders);
request = JsonSerializer.Deserialize<UpdateProfileRequest>("{\"HasMaxParentalRating\":true,\"HasEnabledFolders\":true}")!;
Check("presence flags cannot be forged by JSON", !request.HasMaxParentalRating && !request.HasEnabledFolders);

var allowed = controller.Tags(new UserPolicy { AllowedTags = new[] { "family" } }, new[] { "kids" });
Check("disjoint tag sets cannot fall back to all parent tags", allowed.Length > 0 && !allowed.Contains("family") && !allowed.Contains("kids"));
Check("matching tags survive", controller.Tags(new UserPolicy { AllowedTags = new[] { "kids", "family" } }, new[] { "kids" }).SequenceEqual(new[] { "kids" }));
controller.ControllerContext.HttpContext.User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim("Jellyfin-UserId", Guid.Empty.ToString()) }));
Check("an empty user claim is not a household", controller.Caller() == null);
Check("repeated device fields agree with Jellyfin's last-wins rule",
    controller.DeviceHeader("MediaBrowser DeviceId=\"allowed\", DeviceId=\"actual\"") == "actual");

bool Local(IPAddress address) => IPAddress.IsLoopback(address) || address.ToString().StartsWith("192.168.", StringComparison.Ordinal);
var context = new DefaultHttpContext();
context.Connection.RemoteIpAddress = IPAddress.Parse("192.168.1.20");
Check("a direct LAN connection is local", RequestNetwork.Read(context, Local).IsLocal);
context.Request.Headers["X-Forwarded-For"] = "198.51.100.12";
Check("an unconfigured proxy grants no LAN bypass", !RequestNetwork.Read(context, Local).IsLocal);
var options = new ForwardedHeadersOptions { ForwardedHeaders = ForwardedHeaders.XForwardedFor };
options.KnownProxies.Add(context.Connection.RemoteIpAddress);
using var services = new ServiceCollection().AddSingleton<IOptions<ForwardedHeadersOptions>>(Options.Create(options)).BuildServiceProvider();
context.RequestServices = services;
Check("a trusted proxy's remote client is remote", !RequestNetwork.Read(context, Local).IsLocal);
Check("the real request is not mutated", context.Connection.RemoteIpAddress.ToString() == "192.168.1.20" && context.Request.Headers["X-Forwarded-For"] == "198.51.100.12");
context.Request.Headers["X-Forwarded-For"] = "192.168.1.21";
Check("a trusted proxy's LAN client is local", RequestNetwork.Read(context, Local).IsLocal);
context.Connection.RemoteIpAddress = IPAddress.Parse("192.168.1.99");
Check("an unknown proxy cannot forge a LAN address", !RequestNetwork.Read(context, Local).IsLocal);

// Exercise real controller actions with an in-memory plugin configuration.
// Unexpected service calls throw rather than silently succeeding in the fixture.
var temp = Path.Combine(Path.GetTempPath(), "bonfire-security-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(temp);
try
{
    var paths = ServiceProxy.Make<IApplicationPaths>((method, _) => method.ReturnType == typeof(string) ? temp : null);
    var xml = ServiceProxy.Make<IXmlSerializer>((method, _) => method.Name.StartsWith("Deserialize", StringComparison.Ordinal)
        ? throw new FileNotFoundException() : null);
    var plugin = new Jellyfin.Profiles.Plugin(paths, xml);
    var owner = Guid.NewGuid();
    var child = Guid.NewGuid();
    var other = Guid.NewGuid();
    var live = plugin.Configuration;
    live.Mappings.Add(new ProfileMapping { ProfileUserId = owner, MasterUserId = owner });
    var kid = new ProfileMapping { ProfileUserId = child, MasterUserId = owner, ProfileName = "kid", PinHash = hash, BypassPinOnLocalNetwork = true };
    live.Mappings.Add(kid);
    live.Mappings.Add(new ProfileMapping { ProfileUserId = other, MasterUserId = other, ProfileName = "other", AllowedDeviceIds = new List<string> { "other-tv" } });
    live.KnownDevices.Add(new KnownDevice { DeviceId = "other-tv", MasterUserId = other });
    var childAccount = new User("owner_kid", "default", "default") { Id = child };
    var ownerAccount = new User("owner", "default", "default") { Id = owner };
    var childPolicy = new UserPolicy { IsDisabled = true };
    var ownerPolicy = new UserPolicy();
    var policyWrites = 0;
    var eventApplied = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
    var delayedApplied = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
    Task WritePolicy()
    {
        var count = Interlocked.Increment(ref policyWrites);
        if (count == 2) eventApplied.TrySetResult(true);
        if (count == 3) delayedApplied.TrySetResult(true);
        return Task.CompletedTask;
    }
    var users = ServiceProxy.Make<IUserManager>((method, args) => method.Name switch
    {
        "GetUserById" => (Guid)args![0]! == child ? childAccount : ownerAccount,
        "GetUserDto" => new UserDto { Policy = ((User)args![0]!).Id == child ? childPolicy : ownerPolicy, Configuration = new UserConfiguration() },
        "UpdatePolicyAsync" => WritePolicy(),
        _ => throw new InvalidOperationException("Unexpected user-manager call: " + method.Name)
    });
    var network = ServiceProxy.Make<INetworkManager>((method, _) => method.Name == "IsInLocalNetwork" ? true
        : throw new InvalidOperationException(method.Name));
    var action = new TestController(users, network);
    action.HttpContext.Connection.RemoteIpAddress = IPAddress.Parse("192.168.1.2");
    action.HttpContext.User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim("Jellyfin-UserId", owner.ToString()) }));
    var delete = action.DeleteDevice(new DeleteDeviceRequest { DeviceId = "other-tv" });
    Check("a household cannot delete another household's device", delete is BadRequestObjectResult && live.KnownDevices.Count == 1);
    Check("a rejected deletion leaves other device restrictions intact", live.Mappings.Last().AllowedDeviceIds.SequenceEqual(new[] { "other-tv" }));
    var switched = await action.SwitchProfile(new SwitchProfileRequest { ProfileId = child });
    Check("a disabled profile cannot be switched into", switched.Result is BadRequestObjectResult && childPolicy.IsDisabled);
    childPolicy.IsDisabled = false;
    ownerPolicy.IsDisabled = true;
    switched = await action.SwitchProfile(new SwitchProfileRequest { ProfileId = child });
    Check("disabling the household also blocks its profiles", switched.Result is BadRequestObjectResult);
    ownerPolicy.IsDisabled = false;
    for (var i = 0; i < 5; i++) PinAttemptBudget.TryBegin(child);
    Check("PIN-free LAN checks are allowed", action.VerifyPin(new SwitchProfileRequest { ProfileId = child }) is OkResult);
    Check("a PIN-free check cannot reset another path's guess limit", !PinAttemptBudget.TryBegin(child));
    var libraries = ServiceProxy.Make<ILibraryManager>((method, _) => method.Name == "GetVirtualFolders"
        ? new List<MediaBrowser.Model.Entities.VirtualFolderInfo>() : throw new InvalidOperationException(method.Name));
    using var listener = new ProfileSecurityListener(users, libraries, null!, NullLogger<ProfileSecurityListener>.Instance);
    await listener.SynchronizeAsync(child, CancellationToken.None);
    Check("the native sign-in synchronizer reaches the policy writer", policyWrites == 1);
    await listener.SynchronizeAsync(child, CancellationToken.None);
    Check("an unchanged native profile causes no extra writes", policyWrites == 1);
    await listener.SynchronizeAsync(owner, CancellationToken.None);
    Check("a main-account sign-in never rewrites its own policy", policyWrites == 1);

    EventHandler<SessionEventArgs>? signedIn = null;
    var sessions = ServiceProxy.Make<ISessionManager>((method, args) =>
    {
        if (method.Name == "add_SessionStarted") signedIn += (EventHandler<SessionEventArgs>)args![0]!;
        else if (method.Name == "remove_SessionStarted") signedIn -= (EventHandler<SessionEventArgs>)args![0]!;
        else throw new InvalidOperationException(method.Name);
        return null;
    });
    using var events = new ProfileSecurityListener(users, libraries, sessions, NullLogger<ProfileSecurityListener>.Instance);
    await events.StartAsync(CancellationToken.None);
    var sessionInfo = new SessionInfo(sessions, NullLogger.Instance) { UserId = child };
    var eventType = typeof(SessionEventArgs);
    var constructor = eventType.GetConstructors().FirstOrDefault(c => c.GetParameters().Length == 1
        && c.GetParameters()[0].ParameterType == typeof(SessionInfo));
    var signIn = (SessionEventArgs)(constructor != null ? constructor.Invoke(new object[] { sessionInfo })
        : Activator.CreateInstance(eventType)!);
    if (eventType.GetProperty("SessionInfo")!.CanWrite) eventType.GetProperty("SessionInfo")!.SetValue(signIn, sessionInfo);
    childPolicy.EnableRemoteAccess = true;
    ownerPolicy.EnableRemoteAccess = false;
    for (var i = 0; i < 100; i++) signedIn!(null, signIn);
    await eventApplied.Task.WaitAsync(TimeSpan.FromSeconds(15));
    Check("real session events refresh native profile restrictions", policyWrites == 2 && !childPolicy.EnableRemoteAccess);
    var pending = typeof(ProfileSecurityListener).GetField("_pending", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(events)!;
    Check("a sign-in burst schedules only one worker per profile", (int)pending.GetType().GetProperty("Count")!.GetValue(pending)! == 1);
    // Model Jellyfin's post-sign-in activity write restoring a pre-sign-in copy.
    // The second pass must repair the actual policy, not merely run a timer.
    childPolicy.EnableRemoteAccess = true;
    await delayedApplied.Task.WaitAsync(TimeSpan.FromSeconds(15));
    Check("a delayed stale session save cannot keep weaker restrictions", !childPolicy.EnableRemoteAccess && policyWrites == 3);
    await events.StopAsync(CancellationToken.None);
    Check("shutdown drains workers and unsubscribes from sign-ins", signedIn == null
        && (int)pending.GetType().GetProperty("Count")!.GetValue(pending)! == 0);
}
finally { Directory.Delete(temp, true); }

Console.WriteLine($"{passed} passed, {failed.Count} failed");
return failed.Count == 0 ? 0 : 1;

sealed class TestController : ProfilesController
{
    public TestController(IUserManager? users = null, INetworkManager? network = null)
        : base(users!, null!, null!, null!, network!, NullLogger<ProfilesController>.Instance)
        => ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() };
    public ActionResult? Web(Guid id, string ip) => BeginPinAttempt(ip, id);
    public bool Master(string pin, ProfileMapping row, PluginConfiguration config)
        => VerifyMasterPinLimited(pin, row, config, out _);
    public string[] Tags(UserPolicy master, string[] allowed) => ResolveTagPolicy(master, null, allowed).Allowed;
    public Guid? Caller() => GetCurrentUserId();
    public string? DeviceHeader(string header)
    {
        Request.Headers["Authorization"] = header;
        return GetAuthorizationParameter("DeviceId");
    }
}

public class ServiceProxy : DispatchProxy
{
    public Func<MethodInfo, object?[]?, object?>? Handler;
    public static T Make<T>(Func<MethodInfo, object?[]?, object?> handler) where T : class
    {
        var proxy = Create<T, ServiceProxy>();
        ((ServiceProxy)(object)proxy).Handler = handler;
        return proxy;
    }
    protected override object? Invoke(MethodInfo? method, object?[]? args) => Handler!(method!, args);
}
