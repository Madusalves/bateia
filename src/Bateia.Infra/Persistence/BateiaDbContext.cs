using Bateia.Core.Distribution;
using Bateia.Core.Documents;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Bateia.Infra.Persistence;

public sealed class BateiaDbContext(DbContextOptions<BateiaDbContext> options) : DbContext(options)
{
    /// <summary>Shadow property of the cursor, changed on every save to detect a concurrent writer.</summary>
    internal const string CursorVersion = "Version";

    private const string CursorCnpj = "Cnpj";
    private const string CursorSource = "Source";

    public DbSet<DistributionCursor> Cursors => Set<DistributionCursor>();

    public DbSet<RawDocument> RawDocuments => Set<RawDocument>();

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        configurationBuilder.Properties<Cnpj>().HaveConversion<CnpjConverter>().HaveMaxLength(Cnpj.Length);
        configurationBuilder.Properties<Nsu>().HaveConversion<NsuConverter>();
        configurationBuilder.Properties<DocumentSource>().HaveConversion<DocumentSourceConverter>().HaveMaxLength(16);
        configurationBuilder.Properties<DateTimeOffset>().HaveConversion<UtcConverter>();
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<DistributionCursor>(cursor =>
        {
            cursor.ToTable("cursors");
            cursor.HasKey(c => new { c.Cnpj, c.Source });
            cursor.Property(c => c.Cnpj).HasColumnName("cnpj");
            cursor.Property(c => c.Source).HasColumnName("source");
            cursor.Property(c => c.LastNsu).HasColumnName("last_nsu");
            cursor.Property(c => c.MaxNsu).HasColumnName("max_nsu");
            cursor.Property(c => c.PausedUntil).HasColumnName("paused_until");
            cursor.Property(c => c.PointQueriesPausedUntil).HasColumnName("point_queries_paused_until");
            cursor.Property(c => c.LastSuccessAt).HasColumnName("last_success_at");
            cursor.Property<long>(CursorVersion).HasColumnName("version").IsConcurrencyToken();

            cursor.OwnsMany(c => c.Gaps, gap =>
            {
                gap.ToTable("nsu_gaps");
                gap.WithOwner().HasForeignKey(CursorCnpj, CursorSource);
                gap.Property<Cnpj>(CursorCnpj).HasColumnName("cnpj");
                gap.Property<DocumentSource>(CursorSource).HasColumnName("source");
                gap.Property(g => g.First).HasColumnName("first_nsu");
                gap.Property(g => g.Last).HasColumnName("last_nsu");
                gap.HasKey(CursorCnpj, CursorSource, nameof(NsuGap.First));
            });
        });

        modelBuilder.Entity<RawDocument>(document =>
        {
            document.ToTable("raw_documents");
            document.HasKey(d => d.Id);
            document.Property(d => d.Id).HasColumnName("id");
            document.Property(d => d.Cnpj).HasColumnName("cnpj");
            document.Property(d => d.Source).HasColumnName("source");
            document.Property(d => d.Nsu).HasColumnName("nsu");
            document.Property(d => d.Schema).HasColumnName("schema").HasMaxLength(100);
            document.Property(d => d.Xml).HasColumnName("xml");
            document.Property(d => d.ReceivedAt).HasColumnName("received_at");

            // Last line of defense against duplicates, whatever the code above does.
            document.HasIndex(d => new { d.Cnpj, d.Source, d.Nsu }).IsUnique();

            document.HasOne<DistributionCursor>()
                .WithMany()
                .HasForeignKey(d => new { d.Cnpj, d.Source })
                .OnDelete(DeleteBehavior.Restrict);
        });
    }

    private sealed class CnpjConverter() : ValueConverter<Cnpj, string>(cnpj => cnpj.Value, value => Cnpj.Parse(value));

    private sealed class NsuConverter() : ValueConverter<Nsu, long>(nsu => nsu.Value, value => new Nsu(value));

    private sealed class DocumentSourceConverter() : ValueConverter<DocumentSource, string>(
        source => source.ToCode(),
        code => DocumentSourceExtensions.FromCode(code));

    /// <summary>
    /// SQLite cannot compare or sort DateTimeOffset, and PostgreSQL only accepts UTC: storing a UTC DateTime works in both.
    /// </summary>
    private sealed class UtcConverter() : ValueConverter<DateTimeOffset, DateTime>(
        value => value.UtcDateTime,
        value => new DateTimeOffset(DateTime.SpecifyKind(value, DateTimeKind.Utc)));
}
