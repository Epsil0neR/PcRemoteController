namespace RemoteController.Data.Entities;

/// <remarks>
/// Stored in database by name, so renaming a value requires a migration.
/// </remarks>
public enum UserStatus
{
    /// <summary>Registered, but not approved in desktop application yet.</summary>
    Pending = 0,
    Approved = 1,
    Rejected = 2,
    /// <summary>Was approved before, but access is revoked.</summary>
    Disabled = 3
}
