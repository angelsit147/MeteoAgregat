using MeteoAgregat.Infrastructure.Identity;
using MeteoAgregat.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MeteoAgregat.Infrastructure.Persistence.Configurations;

// Модель квитка перевіряє формат хешу, часові межі та наявність захищеного вмісту.
internal sealed class TicketConfiguration : IEntityTypeConfiguration<AuthTicket>
{
    public void Configure(EntityTypeBuilder<AuthTicket> b)
    {
        b.HasKey(x => x.KeyHash);
        b.Property(x => x.KeyHash).HasMaxLength(64).IsUnicode(false);
        b.Property(x => x.ProtectedTicket).IsRequired();
        b.Property(x => x.RowVersion).IsRowVersion();
        b.HasOne<ApplicationUser>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        b.HasIndex(x => x.AbsoluteExpiresAtUtc);
        b.ToTable("AuthTickets", t =>
        {
            t.HasCheckConstraint(
                "CK_Tickets_KeyHash",
                "DATALENGTH([KeyHash]) = 64 AND [KeyHash] NOT LIKE '%[^0-9a-fA-F]%'"
            );
            t.HasCheckConstraint(
                "CK_Tickets_Lifetime",
                "[LastActivityAtUtc] >= [CreatedAtUtc] AND [AbsoluteExpiresAtUtc] > [LastActivityAtUtc]"
            );
            t.HasCheckConstraint("CK_Tickets_Payload", "DATALENGTH([ProtectedTicket]) > 0");
        });
    }
}

// Модель відновлення пов’язує дайджест токена з користувачем і часовими межами стану.
internal sealed class ResetConfiguration : IEntityTypeConfiguration<PasswordResetState>
{
    public void Configure(EntityTypeBuilder<PasswordResetState> b)
    {
        b.HasKey(x => x.TokenDigest);
        b.Property(x => x.TokenDigest).HasMaxLength(64).IsUnicode(false);
        b.Property(x => x.RowVersion).IsRowVersion();
        b.HasOne<ApplicationUser>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        b.HasIndex(x => x.ExpiresAtUtc);
        b.ToTable("PasswordResetStates", t =>
        {
            t.HasCheckConstraint(
                "CK_Reset_Digest",
                "DATALENGTH([TokenDigest]) = 64 AND [TokenDigest] NOT LIKE '%[^0-9a-fA-F]%'"
            );
            t.HasCheckConstraint(
                "CK_Reset_Lifetime",
                "[ExpiresAtUtc] > [CreatedAtUtc] AND ([ConsumedAtUtc] IS NULL OR [ConsumedAtUtc] >= [CreatedAtUtc])"
            );
        });
    }
}
