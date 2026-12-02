using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace VKeeper.Infraestrutura.Persistencia.Migracoes
{
    /// <inheritdoc />
    public partial class AddNoteSortOrder : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "SortOrder",
                table: "Notes",
                type: "int",
                nullable: false,
                defaultValue: 0);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "SortOrder",
                table: "Notes");
        }
    }
}
