using back.Models;
using Microsoft.EntityFrameworkCore;

namespace back.Data;

public partial class AppDbContext
{
    public DbSet<FormaPagamento> FormasPagamento => Set<FormaPagamento>();
    public DbSet<IntegracaoC6> IntegracoesC6 => Set<IntegracaoC6>();
    public DbSet<ConfirmacaoPix> ConfirmacoesPix => Set<ConfirmacaoPix>();

    private void ConfigurarPagamentos(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<IntegracaoC6>(entity =>
        {
            entity.HasKey(e => new { e.EmpresaId, e.Produto });
            entity.HasQueryFilter(e => e.EmpresaId == CurrentEmpresaId);
            entity.HasOne<Empresas>().WithMany().HasForeignKey(e => e.EmpresaId).OnDelete(DeleteBehavior.Restrict);
            entity.Property(e => e.Produto).HasMaxLength(16);
            entity.Property(e => e.Ambiente).HasMaxLength(16);
            entity.Property(e => e.ClientId).HasMaxLength(256);
        });
        modelBuilder.Entity<FormaPagamento>(entity =>
        {
            entity.HasKey(e => new { e.EmpresaId, e.Tipo });
            entity.HasQueryFilter(e => e.EmpresaId == CurrentEmpresaId);
            entity.HasOne<Empresas>().WithMany().HasForeignKey(e => e.EmpresaId).OnDelete(DeleteBehavior.Restrict);
            entity.Property(e => e.Tipo).HasMaxLength(32);
            entity.Property(e => e.ChavePix).HasMaxLength(77);
            entity.Property(e => e.NomeRecebedor).HasMaxLength(25);
            entity.Property(e => e.CidadeRecebedor).HasMaxLength(15);
        });
        modelBuilder.Entity<ConfirmacaoPix>(entity =>
        {
            entity.HasKey(e => new { e.EmpresaId, e.Id });
            entity.HasQueryFilter(e => e.EmpresaId == CurrentEmpresaId);
            entity.HasOne<Empresas>().WithMany().HasForeignKey(e => e.EmpresaId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<Cliente>().WithMany().HasForeignKey(e => e.ClienteId).OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(e => new { e.EmpresaId, e.VendaId });
            entity.Property(e => e.Valor).HasPrecision(13, 2);
            entity.Property(e => e.CodigoQr).HasMaxLength(64);
        });
    }
}
