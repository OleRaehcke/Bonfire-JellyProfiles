using System;
using System.Collections.Generic;
using System.Linq;
using Jellyfin.Profiles.Configuration;
using Jellyfin.Profiles.Controllers;
using MediaBrowser.Model.Users;

namespace Jellyfin.Profiles.Auth
{
    /// <summary>Enforce the owner's current restrictions on native-client sign-in too.</summary>
    public static class ProfilePolicySafety
    {
        public static void Restrict(UserPolicy owner, UserPolicy profile, ProfileMapping mapping, IEnumerable<Guid> libraryIds)
        {
            if (mapping.ProfileUserId == Guid.Empty || mapping.ProfileUserId == mapping.MasterUserId) return;
            var score = profile.MaxParentalRating;
            var subScore = profile.MaxParentalSubRating;
            var disabled = profile.IsDisabled;
            var all = libraryIds.Where(id => id != Guid.Empty).ToHashSet();
            var ownReach = mapping.EnabledFolders ?? (profile.EnableAllFolders
                ? all.ToList() : (profile.EnabledFolders ?? Array.Empty<Guid>()).ToList());
            var parentReach = owner.EnableAllFolders ? new HashSet<Guid>(all) : (owner.EnabledFolders ?? Array.Empty<Guid>()).ToHashSet();
            parentReach.ExceptWith(owner.BlockedMediaFolders ?? Array.Empty<Guid>());
            var reach = ownReach.Where(parentReach.Contains).Distinct().ToArray();

            ProfilesBaseController.CopyUserPolicy(owner, profile, mapping.ProfileUserId);
            profile.IsDisabled = disabled;
            profile.IsHidden = true;
            (profile.MaxParentalRating, profile.MaxParentalSubRating) = ProfilesBaseController.ClampRating(
                score, subScore, owner.MaxParentalRating, owner.MaxParentalSubRating);
            var tags = ProfilesBaseController.ResolveTagPolicy(owner, mapping.BlockedTags, mapping.AllowedTags);
            profile.BlockedTags = tags.Blocked;
            profile.AllowedTags = tags.Allowed;
            profile.EnableAllFolders = false;
            profile.EnabledFolders = reach;
            profile.BlockedMediaFolders = all.Except(reach)
                .Union(owner.BlockedMediaFolders ?? Array.Empty<Guid>()).ToArray();
        }
    }
}
