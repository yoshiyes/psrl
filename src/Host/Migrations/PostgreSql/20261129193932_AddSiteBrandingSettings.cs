using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Passerelle.Host.Migrations.PostgreSql
{
    /// <inheritdoc />
    public partial class AddSiteBrandingSettings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "FooterCreditName",
                table: "SiteSettings",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true,
                defaultValue: "debugmoi");

            migrationBuilder.AddColumn<string>(
                name: "FooterCreditUrl",
                table: "SiteSettings",
                type: "character varying(250)",
                maxLength: 250,
                nullable: true,
                defaultValue: "https://debugmoi.fr");

            migrationBuilder.AddColumn<string>(
                name: "FooterLeftText",
                table: "SiteSettings",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "LogoFileName",
                table: "SiteSettings",
                type: "character varying(120)",
                maxLength: 120,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "ShowFooterCredit",
                table: "SiteSettings",
                type: "boolean",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<string>(
                name: "SiteName",
                table: "SiteSettings",
                type: "character varying(80)",
                maxLength: 80,
                nullable: false,
                defaultValue: "Passerelle");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "FooterCreditName",
                table: "SiteSettings");

            migrationBuilder.DropColumn(
                name: "FooterCreditUrl",
                table: "SiteSettings");

            migrationBuilder.DropColumn(
                name: "FooterLeftText",
                table: "SiteSettings");

            migrationBuilder.DropColumn(
                name: "LogoFileName",
                table: "SiteSettings");

            migrationBuilder.DropColumn(
                name: "ShowFooterCredit",
                table: "SiteSettings");

            migrationBuilder.DropColumn(
                name: "SiteName",
                table: "SiteSettings");
        }
    }
}
