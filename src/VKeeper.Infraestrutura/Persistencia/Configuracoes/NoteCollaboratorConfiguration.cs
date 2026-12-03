using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using VKeeper.Dominio.Entidades;
using VKeeper.Infraestrutura.Identity;

namespace VKeeper.Infraestrutura.Persistencia.Configuracoes;

public sealed class NoteCollaboratorConfiguration : IEntityTypeConfiguration<NoteCollaborator>
{
    public void Configure(EntityTypeBuilder<NoteCollaborator> builder)
    {
        builder.ToTable("NoteCollaborators");

        builder.HasKey(c => c.Id);
        builder.Property(c => c.Id).ValueGeneratedNever();

        builder.Property(c => c.NoteId).IsRequired();
        builder.Property(c => c.UserId);
        builder.Property(c => c.InvitedByUserId).IsRequired();

        builder.Property(c => c.Email)
            .IsRequired()
            .HasMaxLength(NoteCollaborator.MaxEmailLength);

        builder.Property(c => c.NormalizedEmail)
            .IsRequired()
            .HasMaxLength(NoteCollaborator.MaxEmailLength);

        builder.Property(c => c.InvitationToken)
            .IsRequired()
            .HasMaxLength(NoteCollaborator.MaxTokenLength);

        builder.Property(c => c.AcceptedAtUtc);
        builder.Property(c => c.CreatedAtUtc).IsRequired();
        builder.Property(c => c.UpdatedAtUtc).IsRequired();

        builder.HasOne(c => c.Note)
            .WithMany(n => n.Collaborators)
            .HasForeignKey(c => c.NoteId)
            .OnDelete(DeleteBehavior.Cascade);

        // Restrict delete from AspNetUsers to avoid SQL Server multiple cascade paths (ADR-13).
        builder.HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(c => c.UserId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(c => c.InvitedByUserId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(c => new { c.NoteId, c.NormalizedEmail })
            .IsUnique()
            .HasDatabaseName("UX_NoteCollaborators_NoteId_NormalizedEmail");

        builder.HasIndex(c => c.InvitationToken)
            .IsUnique()
            .HasDatabaseName("UX_NoteCollaborators_InvitationToken");

        builder.HasIndex(c => new { c.UserId, c.NoteId })
            .HasFilter("[UserId] IS NOT NULL")
            .HasDatabaseName("IX_NoteCollaborators_UserId_NoteId");

        builder.HasIndex(c => c.NormalizedEmail)
            .HasFilter("[UserId] IS NULL")
            .HasDatabaseName("IX_NoteCollaborators_NormalizedEmail_Pending");
    }
}
