using back.Models;
using Microsoft.EntityFrameworkCore;

namespace back.Data;

public partial class AppDbContext
{
    public DbSet<CertificadoFiscal> CertificadosFiscais => Set<CertificadoFiscal>();

    private void ConfigurarCertificados(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<CertificadoFiscal>(entity =>
        {
            entity.HasKey(e => new { e.EmpresaId, e.UsuarioId });
            entity.HasQueryFilter(e => e.EmpresaId == CurrentEmpresaId && e.UsuarioId == CurrentUsuarioId);
            entity.HasOne<Empresas>().WithMany().HasForeignKey(e => e.EmpresaId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<Users>().WithMany().HasForeignKey(e => e.UsuarioId).OnDelete(DeleteBehavior.Cascade);
            entity.Property(e => e.NomeArquivo).HasMaxLength(255);
        });
    }
}
