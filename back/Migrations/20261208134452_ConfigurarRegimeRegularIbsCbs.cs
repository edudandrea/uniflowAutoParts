using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace UniflowAutoParts.Api.Migrations
{
    /// <inheritdoc />
    public partial class ConfigurarRegimeRegularIbsCbs : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "AliquotaCbsRegular",
                table: "ConfiguracoesTributarias",
                type: "numeric(7,4)",
                precision: 7,
                scale: 4,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "OptanteRegimeRegularIbsCbs",
                table: "ConfiguracoesTributarias",
                type: "boolean",
                nullable: false,
                defaultValue: false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "AliquotaCbsRegular",
                table: "ConfiguracoesTributarias");

            migrationBuilder.DropColumn(
                name: "OptanteRegimeRegularIbsCbs",
                table: "ConfiguracoesTributarias");
        }
    }
}
