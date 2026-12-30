using System;
using System.IO;
using System.Text.RegularExpressions;
using ExHyperV.Tools;

namespace ExHyperV.Research;

/// <summary>
/// Canonical, owned-folder resolution for a run id or a lab id. The one
/// route from a caller-supplied string to a filesystem path inside the
/// configured research root. R-01 remediation: previously every call
/// site did <c>Path.Combine(root, id)</c> directly, which allowed
/// traversal, UNC, drive-letter and alternate-stream escapes to touch
/// paths outside the root.
/// </summary>
public static class ResearchIdentity
{
    private const int MaxIdLength = 64;

    // Canonical form accepted at every service entry.
    //
    // UUID v7 D-form (preferred, lowercase per RFC 9562) matches this,
    // as does any simple-form lowercase id of 1..64 characters starting
    // with [a-z0-9] and then [a-z0-9._-]*. The character class
    // deliberately excludes every path separator / drive / UNC / colon
    // / alternate-stream byte.
    //
    // Strict lowercase is load-bearing on Windows: the filesystem is
    // case-insensitive, so "abc" and "ABC" would resolve to the same
    // directory while producing two distinct "canonical" ids — breaking
    // identity binding. Reject on input instead.
    private static readonly Regex AllowedIdRegex = new(
        pattern: @"\A[a-z0-9][a-z0-9._-]{0,63}\z",
        options: RegexOptions.Compiled | RegexOptions.CultureInvariant);

    // Reserved Windows device names collide with the filesystem's
    // reserved namespace (CON, PRN, AUX, NUL, COM1..9, LPT1..9) whether
    // or not they carry an extension. Reject them on input.
    private static readonly Regex ReservedWindowsName = new(
        pattern: @"\A(?:con|prn|aux|nul|com[1-9]|lpt[1-9])(?:\.|\z)",
        options: RegexOptions.Compiled | RegexOptions.CultureInvariant);

    /// <summary>
    /// Resolve a caller-supplied run id against the configured evidence
    /// root. Returns the canonical id and the canonical owned folder
    /// path on success; any rejection produces <see cref="ApiErrorKind.InvalidArgument"/>.
    /// </summary>
    public static ApiResponse<ResolvedResearchPath> ResolveRun(ResearchSettings settings, string? runId)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return Resolve(settings.Paths.Evidence, runId, kindPrefix: "run");
    }

    /// <summary>
    /// Resolve a caller-supplied lab id against the configured
    /// workspaces root. See <see cref="ResolveRun"/> for the error
    /// surface.
    /// </summary>
    public static ApiResponse<ResolvedResearchPath> ResolveLab(ResearchSettings settings, string? labId)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return Resolve(settings.Paths.Workspaces, labId, kindPrefix: "lab");
    }

    /// <summary>
    /// Build a <c>{run,lab}.identity.mismatch</c> failure for a
    /// manifest whose embedded id does not match the resolved canonical
    /// id. The error surface is <see cref="ApiErrorKind.NotFound"/>
    /// deliberately, so planted manifests cannot be enumerated.
    /// </summary>
    public static string IdentityMismatchError(string kindPrefix, string requested) =>
        $"{kindPrefix}.identity.mismatch: no readable manifest for id '{requested}'.";

    private static ApiResponse<ResolvedResearchPath> Resolve(string root, string? id, string kindPrefix)
    {
        if (string.IsNullOrWhiteSpace(id))
            return ApiResponse<ResolvedResearchPath>.Fail(
                $"{kindPrefix}.identity.required: id must not be empty.",
                kind: ApiErrorKind.InvalidArgument);

        // Reject long ids upfront so regex has nothing to bite on.
        if (id.Length > MaxIdLength)
            return ApiResponse<ResolvedResearchPath>.Fail(
                $"{kindPrefix}.identity.invalid: id length {id.Length} exceeds {MaxIdLength}.",
                kind: ApiErrorKind.InvalidArgument);

        // No `..` substring, no NUL, no control bytes. The regex's
        // character class rejects path separators ('/', '\\'), colons
        // (drive + ADS), semicolons, pipes and every other reserved
        // Windows reserved char. The leading-char requirement rejects
        // ids that start with '.' or '-'.
        if (!AllowedIdRegex.IsMatch(id) || id.EndsWith('.') || id.Contains("..", StringComparison.Ordinal)
            || ReservedWindowsName.IsMatch(id))
            return ApiResponse<ResolvedResearchPath>.Fail(
                $"{kindPrefix}.identity.invalid: id must match canonical form.",
                kind: ApiErrorKind.InvalidArgument);

        // Defence in depth: even if the allowlist were somehow bypassed,
        // compare the full-resolved path against the canonical root and
        // refuse any result outside it.
        string canonicalRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        string canonicalOwned = Path.GetFullPath(Path.Combine(canonicalRoot, id));
        string rootWithSep = Path.EndsInDirectorySeparator(canonicalRoot)
            ? canonicalRoot
            : canonicalRoot + Path.DirectorySeparatorChar;

        if (!canonicalOwned.StartsWith(rootWithSep, StringComparison.OrdinalIgnoreCase)
            || canonicalOwned.Length <= rootWithSep.Length)
            return ApiResponse<ResolvedResearchPath>.Fail(
                $"{kindPrefix}.identity.invalid: resolved path escapes the configured root.",
                kind: ApiErrorKind.InvalidArgument);

        return ApiResponse<ResolvedResearchPath>.Ok(new ResolvedResearchPath(id, canonicalOwned));
    }
}

/// <summary>
/// Canonical, verified identity + owned folder path, returned by
/// <see cref="ResearchIdentity.ResolveRun"/> and <see cref="ResearchIdentity.ResolveLab"/>.
/// </summary>
/// <param name="CanonicalId">The accepted identifier in its canonical form.</param>
/// <param name="OwnedFolder">The absolute, canonicalised folder inside the configured research root.</param>
public sealed record ResolvedResearchPath(string CanonicalId, string OwnedFolder);
