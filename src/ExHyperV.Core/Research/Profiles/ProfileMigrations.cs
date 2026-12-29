using ExHyperV.Tools;

namespace ExHyperV.Research;

/// <summary>Maps older profile schema versions forward to the current one.</summary>
internal static class ProfileMigrations
{
    /// <summary>Highest schema version the loader currently understands.</summary>
    public const string CurrentSchemaVersion = "0.1.1";

    /// <summary>
    /// Legacy schema version. A v0.1.0 profile loads unchanged (it predates
    /// the <see cref="Profile.Settings"/> block, so it simply has no overlay).
    /// </summary>
    public const string LegacySchemaVersion = "0.1.0";

    /// <summary>Returns the profile unchanged when a supported version, else fails closed.</summary>
    /// <remarks>
    /// <para>
    /// v0.1.0 and v0.1.1 are both loadable. The only difference is that
    /// v0.1.1 profiles may carry a <see cref="Profile.Settings"/> block; a
    /// v0.1.0 profile with a non-null Settings block is a hard failure
    /// (<c>profile.settings.requiresV0_1_1</c>) so an old tool writing a new
    /// profile doesn't slip through.
    /// </para>
    /// <para>
    /// Any other version is rejected with <c>profile.schemaVersion.unsupported</c>
    /// so a profile from a future build cannot silently load with missing fields.
    /// </para>
    /// </remarks>
    public static ApiResponse<Profile> Migrate(Profile profile)
    {
        if (profile.SchemaVersion is CurrentSchemaVersion or LegacySchemaVersion)
        {
            if (profile.SchemaVersion == LegacySchemaVersion && profile.Settings is not null)
                return ApiResponse<Profile>.Fail(
                    $"profile.settings.requiresV0_1_1: profile '{profile.Id}' declares schemaVersion '{LegacySchemaVersion}' but carries a 'settings' block (introduced in '{CurrentSchemaVersion}').",
                    kind: ApiErrorKind.InvalidArgument);
            return ApiResponse<Profile>.Ok(profile);
        }

        return ApiResponse<Profile>.Fail(
            $"profile.schemaVersion.unsupported: '{profile.SchemaVersion}' is not known. Current schema version is {CurrentSchemaVersion} (also accepts {LegacySchemaVersion}).",
            kind: ApiErrorKind.Unsupported);
    }
}
