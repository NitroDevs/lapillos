using Microsoft.EntityFrameworkCore;

namespace Lapillos;

/// <summary>What an <see cref="AgentToken"/> may do through the MCP server.</summary>
public enum AgentAccess
{
    /// <summary>The read tools only.</summary>
    Read,
    /// <summary>The read tools, and the tools that write while <c>Mcp:Write</c> is on.</summary>
    Write,
}

/// <summary>
/// What an agent signs in to the MCP server with, as the Person who made it (ADR 0017). Kept only as a hash: the token
/// itself is shown once, when it is made.
/// </summary>
public class AgentToken
{
    public Guid Id { get; set; }
    public Guid PersonId { get; set; }
    /// <summary>What the Person called it, such as "Claude Code". An agent's Sections are marked with it.</summary>
    public string Name { get; set; } = "";
    public string TokenHash { get; set; } = "";
    public AgentAccess Access { get; set; }
    /// <summary>Whether what the agent reads includes the text of personal Sources and of parts marked personal.</summary>
    public bool IncludesPersonal { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime ExpiresAt { get; set; }
    public DateTime? LastUsedAt { get; set; }
}

public static class AgentTokenLimits
{
    /// <summary>The most tokens one Person may have.</summary>
    public const int MostPerPerson = 10;
    /// <summary>The longest name a token may have.</summary>
    public const int MaxName = 100;
    public const int ShortestDays = 1;
    public const int LongestDays = 365;
    public const int DefaultDays = 90;
}

public static class AgentTokenModel
{
    public static void Configure(ModelBuilder model) => model.Entity<AgentToken>(token =>
    {
        token.ToTable("AgentTokens");
        token.Property(t => t.Name).HasMaxLength(AgentTokenLimits.MaxName);
        token.Property(t => t.TokenHash).HasMaxLength(64);
        token.HasIndex(t => t.TokenHash).IsUnique();
        token.Property(t => t.Access).HasConversion<string>().HasMaxLength(10);
        token.HasOne<Person>().WithMany().HasForeignKey(t => t.PersonId).OnDelete(DeleteBehavior.Cascade);
    });
}
