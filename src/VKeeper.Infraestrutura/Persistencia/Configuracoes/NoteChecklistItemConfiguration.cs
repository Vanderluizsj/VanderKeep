using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using VKeeper.Dominio.Entidades;

namespace VKeeper.Infraestrutura.Persistencia.Configuracoes;

public sealed class NoteChecklistItemConfiguration : IEntityTypeConfiguration<NoteChecklistItem>
{
    public void Configure(EntityTypeBuilder<NoteChecklistItem> builder)
    {
        builder.ToTable("NoteChecklistItems");

        builder.HasKey(i => i.Id);
        builder.Property(i => i.Id).ValueGeneratedNever();

        builder.Property(i => i.NoteId).IsRequired();

        builder.Property(i => i.Text)
            .IsRequired()
            .HasMaxLength(NoteChecklistItem.MaxTextLength);

        builder.Property(i => i.IsChecked).IsRequired();
        builder.Property(i => i.SortOrder).IsRequired();
        builder.Property(i => i.CreatedAtUtc).IsRequired();
        builder.Property(i => i.UpdatedAtUtc).IsRequired();

        builder.HasOne<Note>()
            .WithMany(n => n.ChecklistItems)
            .HasForeignKey(i => i.NoteId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(i => new { i.NoteId, i.SortOrder })
            .HasDatabaseName("IX_NoteChecklistItems_NoteId_SortOrder");
    }
}
