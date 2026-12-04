using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MediaLib.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class PortageSymfony : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "EditeurId",
                table: "Livres",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "AppelsJson",
                table: "Decisions",
                type: "TEXT",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "SessionId",
                table: "Conversations",
                type: "TEXT",
                maxLength: 64,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "Editeurs",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Nom = table.Column<string>(type: "TEXT", maxLength: 150, nullable: false),
                    Pays = table.Column<string>(type: "TEXT", maxLength: 80, nullable: true),
                    Adresse = table.Column<string>(type: "TEXT", maxLength: 300, nullable: true),
                    Telephone = table.Column<string>(type: "TEXT", maxLength: 30, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Editeurs", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Livres_EditeurId",
                table: "Livres",
                column: "EditeurId");

            migrationBuilder.CreateIndex(
                name: "IX_Conversations_SessionId",
                table: "Conversations",
                column: "SessionId");

            migrationBuilder.CreateIndex(
                name: "IX_Editeurs_Nom",
                table: "Editeurs",
                column: "Nom",
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_Livres_Editeurs_EditeurId",
                table: "Livres",
                column: "EditeurId",
                principalTable: "Editeurs",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Livres_Editeurs_EditeurId",
                table: "Livres");

            migrationBuilder.DropTable(
                name: "Editeurs");

            migrationBuilder.DropIndex(
                name: "IX_Livres_EditeurId",
                table: "Livres");

            migrationBuilder.DropIndex(
                name: "IX_Conversations_SessionId",
                table: "Conversations");

            migrationBuilder.DropColumn(
                name: "EditeurId",
                table: "Livres");

            migrationBuilder.DropColumn(
                name: "AppelsJson",
                table: "Decisions");

            migrationBuilder.DropColumn(
                name: "SessionId",
                table: "Conversations");
        }
    }
}
