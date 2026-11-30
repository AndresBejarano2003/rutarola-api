using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RutaRola.Infrastructure.Persistencia.Migraciones
{
    /// <inheritdoc />
    public partial class PlantillasWhatsappMeta : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "idioma_meta",
                table: "plantillas_mensaje",
                type: "character varying(15)",
                maxLength: 15,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "plantilla_meta",
                table: "plantillas_mensaje",
                type: "character varying(512)",
                maxLength: 512,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_mensajes_whatsapp_id_externo",
                table: "mensajes_whatsapp",
                column: "id_externo");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_mensajes_whatsapp_id_externo",
                table: "mensajes_whatsapp");

            migrationBuilder.DropColumn(
                name: "idioma_meta",
                table: "plantillas_mensaje");

            migrationBuilder.DropColumn(
                name: "plantilla_meta",
                table: "plantillas_mensaje");
        }
    }
}
