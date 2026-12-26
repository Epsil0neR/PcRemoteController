namespace RemoteController.Data.Entities;

public class UserRecord
{
    public int Id { get; set; }

    /// <summary>
    /// Null when user is registered via Google and has no local login.
    /// </summary>
    public string? Username { get; set; }

    /// <summary>
    /// <see cref="Username"/> in upper case. Makes user names unique regardless of case,
    /// because SQLite can compare case-insensitively only ASCII characters.
    /// </summary>
    public string? NormalizedUsername { get; set; }

    /// <summary>
    /// Null when user has no local login.
    /// </summary>
    public string? PasswordHash { get; set; }

    public required string DisplayName { get; set; }

    /// <summary>
    /// Unique and permanent Google account identifier. Null when Google account is not linked.
    /// </summary>
    public string? GoogleSubject { get; set; }

    public string? GoogleEmail { get; set; }

    public UserStatus Status { get; set; }

    public DateTime CreatedAt { get; set; }

    public DateTime? ApprovedAt { get; set; }

    public List<UserSession> Sessions { get; } = [];
}
