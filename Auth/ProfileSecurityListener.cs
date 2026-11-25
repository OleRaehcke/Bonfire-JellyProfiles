using System;
using System.Collections.Concurrent;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Profiles.Controllers;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Session;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Profiles.Auth
{
    /// <summary>
    /// Native apps never visit /switch. Reconcile after authentication has released
    /// Jellyfin's user lock, then again after its delayed session activity save.
    /// </summary>
    public sealed class ProfileSecurityListener : IHostedService, IDisposable
    {
        private readonly IUserManager _users;
        private readonly ILibraryManager _libraries;
        private readonly ISessionManager _sessions;
        private readonly ILogger<ProfileSecurityListener> _logger;
        private readonly CancellationTokenSource _stop = new();
        private readonly SemaphoreSlim _gate = new(1, 1);
        private readonly ConcurrentDictionary<Task, byte> _pending = new();
        private readonly ConcurrentDictionary<Guid, byte> _queuedUsers = new();

        public ProfileSecurityListener(IUserManager users, ILibraryManager libraries,
            ISessionManager sessions, ILogger<ProfileSecurityListener> logger)
            => (_users, _libraries, _sessions, _logger) = (users, libraries, sessions, logger);

        public Task StartAsync(CancellationToken cancellationToken)
        {
            _sessions.SessionStarted += Started;
            return Task.CompletedTask;
        }

        private void Started(object? sender, SessionEventArgs args)
        {
            try { Queue(args); }
            catch (Exception ex) { _logger.LogError(ex, "ProfilesPlugin: could not queue a profile security refresh."); }
        }

        private void Queue(SessionEventArgs args)
        {
            var userId = args?.SessionInfo?.UserId ?? Guid.Empty;
            if (userId == Guid.Empty || _stop.IsCancellationRequested) return;
            if (!_queuedUsers.TryAdd(userId, 0)) return;
            var token = _stop.Token;
            var task = Task.Run(async () =>
            {
                try
                {
                    // Never take ConfigLock on Jellyfin's synchronous authentication
                    // callback. Also coalesce rapid sign-ins to one refresh per user.
                    var snapshot = ProfilesBaseController.ReadConfigSnapshot();
                    if (snapshot?.Mappings.Any(m => m.ProfileUserId == userId && m.MasterUserId != userId) != true) return;
                    await SynchronizeAsync(userId, token).ConfigureAwait(false);
                    await Task.Delay(TimeSpan.FromSeconds(5), token).ConfigureAwait(false);
                    await SynchronizeAsync(userId, token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested) { }
                catch (Exception ex) { _logger.LogError(ex, "ProfilesPlugin: could not refresh profile restrictions for {UserId}.", userId); }
                finally { _queuedUsers.TryRemove(userId, out _); }
            });
            _pending.TryAdd(task, 0);
            _ = task.ContinueWith(completed => { _pending.TryRemove(completed, out _); }, TaskScheduler.Default);
        }

        public async Task SynchronizeAsync(Guid userId, CancellationToken cancellationToken)
        {
            await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                var config = ProfilesBaseController.ReadConfigSnapshot();
                var mapping = config?.Mappings.FirstOrDefault(m => m.ProfileUserId == userId && m.MasterUserId != userId);
                if (mapping == null) return;
                var profile = _users.GetUserById(userId);
                var owner = _users.GetUserById(mapping.MasterUserId);
                if (profile == null || owner == null) return;
                var policy = _users.GetUserDto(profile, string.Empty).Policy;
                var ownerPolicy = _users.GetUserDto(owner, string.Empty).Policy;
                if (policy.IsDisabled || ownerPolicy.IsDisabled) return;
                var before = JsonSerializer.Serialize(policy);
                var folders = _libraries.GetVirtualFolders().Select(folder => Guid.TryParse(folder.ItemId, out var id) ? id : Guid.Empty);
                ProfilePolicySafety.Restrict(ownerPolicy, policy, mapping, folders);
                if (before != JsonSerializer.Serialize(policy))
                    await _users.UpdatePolicyAsync(userId, policy).ConfigureAwait(false);
            }
            finally { _gate.Release(); }
        }

        public async Task StopAsync(CancellationToken cancellationToken)
        {
            _sessions.SessionStarted -= Started;
            _stop.Cancel();
            await Task.WhenAll(_pending.Keys).WaitAsync(cancellationToken).ConfigureAwait(false);
            _pending.Clear();
        }

        public void Dispose() { _stop.Dispose(); _gate.Dispose(); }
    }
}
