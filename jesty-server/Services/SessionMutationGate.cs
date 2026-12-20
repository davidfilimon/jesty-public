namespace Jesty.Music.Api.Services;

/// <summary>
/// Serializes refresh-token rotation with password changes, password resets and
/// session revocations inside this process. Without it, a password change that
/// runs between the revoke and the insert of a rotation lets the replacement
/// token escape the revocation and keeps the session signed in.
/// </summary>
internal static class SessionMutationGate
{
    private static readonly SemaphoreSlim Gate = new(1, 1);

    public static Task WaitAsync(CancellationToken cancellationToken = default) =>
        Gate.WaitAsync(cancellationToken);

    public static void Release() => Gate.Release();
}
