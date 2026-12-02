using Andor.Communications.Infrastructure.Context;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Andor.Communications.Infrastructure.Migrations
{
    /// <summary>
    /// In-app messages keep the notification type key and its values (JSON, keys without &lt;&gt;), so the app can
    /// offer actions such as accepting an account invite from the bell. Existing messages stay with both null.
    /// </summary>
    [DbContext(typeof(CommunicationContext))]
    [Migration("20261202140000_MessageTypeAndData")]
    public partial class MessageTypeAndData : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Type",
                schema: "Communication",
                table: "Message",
                type: "nvarchar(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Data",
                schema: "Communication",
                table: "Message",
                type: "nvarchar(max)",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(name: "Type", schema: "Communication", table: "Message");
            migrationBuilder.DropColumn(name: "Data", schema: "Communication", table: "Message");
        }
    }
}
