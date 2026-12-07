using Andor.Accounts.Infrastructure.Context;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Andor.Accounts.Infrastructure.Migrations
{
    /// <summary>
    /// Readers use row versions instead of shared locks, so the authorization read of a request no longer deadlocks
    /// with the movements other members are saving (#255). Azure SQL Database already has it on: nothing happens there.
    /// </summary>
    [DbContext(typeof(AccountsContext))]
    [Migration("20261207210000_ReadCommittedSnapshot")]
    public partial class ReadCommittedSnapshot : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
            // ALTER DATABASE cannot run inside a transaction
            => migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM sys.databases WHERE database_id = DB_ID() AND is_read_committed_snapshot_on = 0)
                    ALTER DATABASE CURRENT SET READ_COMMITTED_SNAPSHOT ON WITH ROLLBACK IMMEDIATE;
                """, suppressTransaction: true);

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Left on: turning it off would bring the deadlocks back.
        }
    }
}
