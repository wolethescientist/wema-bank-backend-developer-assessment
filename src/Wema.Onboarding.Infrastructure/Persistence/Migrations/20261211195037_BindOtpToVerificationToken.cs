using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Wema.Onboarding.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class BindOtpToVerificationToken : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // OTPs issued before this migration get an all-zero hash, which no token can match: those
            // pending customers simply start onboarding again.
            migrationBuilder.AddColumn<byte[]>(
                name: "VerificationTokenHash",
                table: "OtpChallenges",
                type: "binary(32)",
                fixedLength: true,
                maxLength: 32,
                nullable: false,
                defaultValue: new byte[0]);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "VerificationTokenHash",
                table: "OtpChallenges");
        }
    }
}
