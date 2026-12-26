namespace RemoteController.Data.Entities;

/// <summary>
/// Single logged in device of a user.
/// </summary>
public class UserSession
{
    public int Id { get; set; }

    public int UserId { get; set; }

    public UserRecord User { get; set; } = null!;

    /// <summary>
    /// Hash of session token. Token itself is known only to client, so database file can not be used to log in.
    /// </summary>
    public required string TokenHash { get; set; }

    public DateTime CreatedAt { get; set; }

    public DateTime LastSeenAt { get; set; }

    public string? DeviceInfo { get; set; }
}
