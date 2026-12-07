using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace UniflowAutoParts.Api.Migrations
{
    /// <inheritdoc />
    public partial class AdicionarAliquotasEfetivasSimplesNacional : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "AliquotaEfetivaCbsSimples",
                table: "ConfiguracoesTributarias",
                type: "numeric(7,4)",
                precision: 7,
                scale: 4,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "AliquotaEfetivaIbsSimples",
                table: "ConfiguracoesTributarias",
                type: "numeric(7,4)",
                precision: 7,
                scale: 4,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "AliquotaEfetivaCbsSimples",
                table: "ConfiguracoesTributarias");

            migrationBuilder.DropColumn(
                name: "AliquotaEfetivaIbsSimples",
                table: "ConfiguracoesTributarias");
        }
    }
}
