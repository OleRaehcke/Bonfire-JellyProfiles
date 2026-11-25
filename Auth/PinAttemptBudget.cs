using System;
using Jellyfin.Profiles.Controllers;

namespace Jellyfin.Profiles.Auth
{
    /// <summary>
    /// All routes that verify an account's PIN spend the same allowance. An IP
    /// address, another client or a management operation cannot buy extra guesses.
    /// </summary>
    public static class PinAttemptBudget
    {
        public static bool TryBegin(Guid accountId)
        {
            if (accountId == Guid.Empty) return false;
            var key = accountId.ToString("N");
            // Short-circuit: requests already refused by the short window must not
            // exhaust the daily allowance without ever checking a PIN.
            return RateLimiter.ClientPin.TryBegin(key) && RateLimiter.ClientPinDaily.TryBegin(key);
        }

        public static TimeSpan RetryAfter(Guid accountId)
        {
            var key = accountId.ToString("N");
            var shortWait = RateLimiter.ClientPin.RetryAfter(key);
            var dayWait = RateLimiter.ClientPinDaily.RetryAfter(key);
            return shortWait > dayWait ? shortWait : dayWait;
        }

        /// <summary>Call only after a supplied PIN has actually matched.</summary>
        public static void Verified(Guid accountId)
        {
            var key = accountId.ToString("N");
            RateLimiter.ClientPin.Reset(key);
            RateLimiter.ClientPinDaily.Reset(key);
        }
    }
}
