using Finanzas.Domain.Auditoria;
using Finanzas.Domain.IntegracionContable;
using Microsoft.EntityFrameworkCore;

namespace Finanzas.Infrastructure.IntegracionContable;

internal sealed class IntegracionContableDbContext(DbContextOptions<IntegracionContableDbContext> opciones) : DbContext(opciones)
{
    internal DbSet<IntegracionContableLote> IntegracionesContablesLote => Set<IntegracionContableLote>();
    internal DbSet<AuditoriaFinanciera> AuditoriasFinancieras => Set<AuditoriaFinanciera>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<AuditoriaFinanciera>(entity =>
        {
            entity.ToTable("AuditoriaFinanciera", "finanzas");
            entity.HasKey(x => x.IdAuditoriaFinanciera);
            entity.Property(x => x.IdAuditoriaFinanciera).HasColumnName("idAuditoriaFinanciera");
            entity.Property(x => x.Modulo).HasColumnName("modulo").HasMaxLength(50).IsRequired();
            entity.Property(x => x.Entidad).HasColumnName("entidad").HasMaxLength(100).IsRequired();
            entity.Property(x => x.IdRegistro).HasColumnName("idRegistro").HasMaxLength(100).IsRequired();
            entity.Property(x => x.Accion).HasColumnName("accion").HasMaxLength(50).IsRequired();
            entity.Property(x => x.EstadoAnteriorJson).HasColumnName("estadoAnteriorJson").HasColumnType("nvarchar(max)");
            entity.Property(x => x.EstadoNuevoJson).HasColumnName("estadoNuevoJson").HasColumnType("nvarchar(max)");
            entity.Property(x => x.DetalleJson).HasColumnName("detalleJson").HasColumnType("nvarchar(max)");
            entity.Property(x => x.Descripcion).HasColumnName("descripcion").HasMaxLength(500);
            entity.Property(x => x.UsuarioAccion).HasColumnName("usuarioAccion");
            entity.Property(x => x.FechaAccion).HasColumnName("fechaAccion");
            entity.Property(x => x.IpOrigen).HasColumnName("ipOrigen").HasMaxLength(45);
            entity.Property(x => x.CorrelationId).HasColumnName("correlationId").HasMaxLength(100);
        });

        modelBuilder.Entity<IntegracionContableLote>(entity =>
        {
            entity.ToTable("IntegracionContableLote", "finanzas");
            entity.HasKey(x => x.IdIntegracionContableLote);
            entity.Property(x => x.NumeroLote).HasMaxLength(50).IsRequired();
            entity.Property(x => x.OrigenIntegracion).HasMaxLength(30).IsRequired();
            entity.Property(x => x.FechaTransaccion).HasColumnType("date");
            entity.Property(x => x.Referencia).HasMaxLength(150).IsRequired();
            entity.Property(x => x.NombreArchivo).HasMaxLength(255).IsRequired();
            entity.Property(x => x.RutaArchivo).HasMaxLength(500);
            entity.Property(x => x.TotalDebito).HasColumnType("decimal(17,2)");
            entity.Property(x => x.TotalCredito).HasColumnType("decimal(17,2)");
            entity.Property(x => x.CorrelationId).HasMaxLength(100);
            entity.Property(x => x.MensajeResultado).HasMaxLength(1000);
            entity.Property(x => x.CodigoResultado).HasMaxLength(50);
            entity.Property(x => x.DetalleError).HasColumnType("nvarchar(max)");
            entity.Property(x => x.RequestSoap).HasColumnType("nvarchar(max)");
            entity.Property(x => x.ResponseSoap).HasColumnType("nvarchar(max)");
            entity.HasIndex(x => new { x.NumeroLote, x.OrigenIntegracion }).IsUnique();
        });

        modelBuilder.Entity<IntegracionContableLoteLinea>(entity =>
        {
            entity.ToTable("IntegracionContableLoteLinea", "finanzas");
            entity.HasKey(x => x.IdIntegracionContableLoteLinea);
            entity.Property(x => x.NumeroCuenta).HasMaxLength(50).IsRequired();
            entity.Property(x => x.Descripcion).HasMaxLength(255);
            entity.Property(x => x.MontoDebito).HasColumnType("decimal(17,2)");
            entity.Property(x => x.MontoCredito).HasColumnType("decimal(17,2)");
            entity.HasIndex(x => new { x.IdIntegracionContableLote, x.OrdenLinea }).IsUnique();
            entity.HasOne(x => x.Lote)
                .WithMany(x => x.Lineas)
                .HasForeignKey(x => x.IdIntegracionContableLote)
                .OnDelete(DeleteBehavior.Cascade);
        });
    }
}
