using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PrenotaConMe.Modules.Notifications.Domain;
using PrenotaConMe.Modules.Users.Domain;

namespace PrenotaConMe.Modules.Notifications.Persistence;

internal sealed class WhatsAppAccountConfiguration : IEntityTypeConfiguration<WhatsAppAccount>
{
    public void Configure(EntityTypeBuilder<WhatsAppAccount> builder)
    {
        builder.ToTable("whatsapp_accounts");
        builder.Property(a => a.PhoneNumberId).HasMaxLength(32).IsRequired();
        builder.Property(a => a.WabaId).HasMaxLength(32).IsRequired();
        builder.Property(a => a.DisplayPhoneNumber).HasMaxLength(32).IsRequired();
        builder.Property(a => a.VerifiedName).HasMaxLength(256);
        builder.Property(a => a.ProtectedToken).HasMaxLength(2048);
        builder.HasIndex(a => a.TenantId).IsUnique().HasDatabaseName("ix_whatsapp_accounts_tenant_unique");

        // The webhook finds the business by the number that received the message.
        builder.HasIndex(a => a.PhoneNumberId).IsUnique();
    }
}

internal sealed class WhatsAppLinkConfiguration : IEntityTypeConfiguration<WhatsAppLink>
{
    public void Configure(EntityTypeBuilder<WhatsAppLink> builder)
    {
        builder.ToTable("whatsapp_links");
        builder.Property(l => l.WaId).HasMaxLength(32).IsRequired();
        builder.HasIndex(l => new { l.TenantId, l.UserId }).IsUnique();
        builder.HasIndex(l => new { l.TenantId, l.WaId }).IsUnique();
        builder.HasOne<UserAccount>().WithMany().HasForeignKey(l => l.UserId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class WhatsAppLinkTokenConfiguration : IEntityTypeConfiguration<WhatsAppLinkToken>
{
    public void Configure(EntityTypeBuilder<WhatsAppLinkToken> builder)
    {
        builder.ToTable("whatsapp_link_tokens");
        builder.Property(t => t.Code).HasMaxLength(WhatsAppLinkToken.Prefix.Length + WhatsAppLinkToken.CodeLength).IsRequired();
        builder.HasIndex(t => t.Code).IsUnique();
        builder.HasOne<UserAccount>().WithMany().HasForeignKey(t => t.UserId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class WhatsAppInboundMessageConfiguration : IEntityTypeConfiguration<WhatsAppInboundMessage>
{
    public void Configure(EntityTypeBuilder<WhatsAppInboundMessage> builder)
    {
        builder.ToTable("whatsapp_inbound_messages");
        builder.HasKey(m => m.MessageId);
        builder.Property(m => m.MessageId).HasMaxLength(256);
        builder.HasIndex(m => m.ReceivedAt);
    }
}
