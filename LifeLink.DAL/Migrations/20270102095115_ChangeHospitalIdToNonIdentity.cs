using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LifeLink.DAL.Migrations
{
    /// <inheritdoc />
    public partial class ChangeHospitalIdToNonIdentity : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                ALTER TABLE [dbo].[AppointmentSlots] DROP CONSTRAINT [FK_AppointmentSlots_Hospitals_HospitalId];
                ALTER TABLE [dbo].[BloodBatches] DROP CONSTRAINT [FK_BloodBatches_Hospitals_HospitalId];
                ALTER TABLE [dbo].[BloodDonations] DROP CONSTRAINT [FK_BloodDonations_Hospitals_TargetHospitalId];
                ALTER TABLE [dbo].[BloodDonations] DROP CONSTRAINT [FK_BloodDonations_Hospitals_VerifiedByHospitalId];
                ALTER TABLE [dbo].[BloodExchangeTransactions] DROP CONSTRAINT [FK_BloodExchangeTransactions_Hospitals_HospitalId];
                ALTER TABLE [dbo].[BloodInventories] DROP CONSTRAINT [FK_BloodInventories_Hospitals_HospitalId];
                ALTER TABLE [dbo].[BloodRequests] DROP CONSTRAINT [FK_BloodRequests_Hospitals_HospitalId];
                ALTER TABLE [dbo].[Campaigns] DROP CONSTRAINT [FK_Campaigns_Hospitals_HospitalId];
                ALTER TABLE [dbo].[DonationRequests] DROP CONSTRAINT [FK_DonationRequests_Hospitals_HospitalId];
                ALTER TABLE [dbo].[Users] DROP CONSTRAINT [FK_Users_Hospitals_HospitalId];

                CREATE TABLE [dbo].[Hospitals_New] (
                    [Id] int NOT NULL,
                    [Name] nvarchar(max) NOT NULL,
                    [Address] nvarchar(max) NOT NULL,
                    [PhoneNumber] nvarchar(max) NOT NULL,
                    [Email] nvarchar(max) NOT NULL,
                    [Latitude] float NOT NULL,
                    [Longitude] float NOT NULL,
                    [CreatedAt] datetime2 NOT NULL,
                    [UpdatedAt] datetime2 NULL,
                    [IsDeleted] bit NOT NULL,
                    [DeletedAt] datetime2 NULL,
                    [BedsCount] int NOT NULL CONSTRAINT [DF_Hospitals_New_BedsCount] DEFAULT 0,
                    [City] nvarchar(100) NOT NULL CONSTRAINT [DF_Hospitals_New_City] DEFAULT N'',
                    [FoundedYear] int NULL,
                    [Status] nvarchar(20) NOT NULL CONSTRAINT [DF_Hospitals_New_Status] DEFAULT N'Approved',
                    CONSTRAINT [PK_Hospitals_New] PRIMARY KEY ([Id])
                );

                INSERT INTO [dbo].[Hospitals_New] (
                    [Id], [Name], [Address], [PhoneNumber], [Email], [Latitude], [Longitude],
                    [CreatedAt], [UpdatedAt], [IsDeleted], [DeletedAt], [BedsCount], [City], [FoundedYear], [Status]
                )
                SELECT
                    [Id], [Name], [Address], [PhoneNumber], [Email], [Latitude], [Longitude],
                    [CreatedAt], [UpdatedAt], [IsDeleted], [DeletedAt], [BedsCount], [City], [FoundedYear], [Status]
                FROM [dbo].[Hospitals];

                DROP TABLE [dbo].[Hospitals];
                EXEC sp_rename N'dbo.Hospitals_New', N'Hospitals';
                EXEC sp_rename N'dbo.PK_Hospitals_New', N'PK_Hospitals', N'OBJECT';

                ALTER TABLE [dbo].[AppointmentSlots] WITH CHECK ADD CONSTRAINT [FK_AppointmentSlots_Hospitals_HospitalId] FOREIGN KEY([HospitalId]) REFERENCES [dbo].[Hospitals] ([Id]) ON DELETE CASCADE;
                ALTER TABLE [dbo].[BloodBatches] WITH CHECK ADD CONSTRAINT [FK_BloodBatches_Hospitals_HospitalId] FOREIGN KEY([HospitalId]) REFERENCES [dbo].[Hospitals] ([Id]);
                ALTER TABLE [dbo].[BloodDonations] WITH CHECK ADD CONSTRAINT [FK_BloodDonations_Hospitals_TargetHospitalId] FOREIGN KEY([TargetHospitalId]) REFERENCES [dbo].[Hospitals] ([Id]);
                ALTER TABLE [dbo].[BloodDonations] WITH CHECK ADD CONSTRAINT [FK_BloodDonations_Hospitals_VerifiedByHospitalId] FOREIGN KEY([VerifiedByHospitalId]) REFERENCES [dbo].[Hospitals] ([Id]) ON DELETE SET NULL;
                ALTER TABLE [dbo].[BloodExchangeTransactions] WITH CHECK ADD CONSTRAINT [FK_BloodExchangeTransactions_Hospitals_HospitalId] FOREIGN KEY([HospitalId]) REFERENCES [dbo].[Hospitals] ([Id]) ON DELETE CASCADE;
                ALTER TABLE [dbo].[BloodInventories] WITH CHECK ADD CONSTRAINT [FK_BloodInventories_Hospitals_HospitalId] FOREIGN KEY([HospitalId]) REFERENCES [dbo].[Hospitals] ([Id]) ON DELETE CASCADE;
                ALTER TABLE [dbo].[BloodRequests] WITH CHECK ADD CONSTRAINT [FK_BloodRequests_Hospitals_HospitalId] FOREIGN KEY([HospitalId]) REFERENCES [dbo].[Hospitals] ([Id]) ON DELETE CASCADE;
                ALTER TABLE [dbo].[Campaigns] WITH CHECK ADD CONSTRAINT [FK_Campaigns_Hospitals_HospitalId] FOREIGN KEY([HospitalId]) REFERENCES [dbo].[Hospitals] ([Id]) ON DELETE SET NULL;
                ALTER TABLE [dbo].[DonationRequests] WITH CHECK ADD CONSTRAINT [FK_DonationRequests_Hospitals_HospitalId] FOREIGN KEY([HospitalId]) REFERENCES [dbo].[Hospitals] ([Id]) ON DELETE SET NULL;
                ALTER TABLE [dbo].[Users] WITH CHECK ADD CONSTRAINT [FK_Users_Hospitals_HospitalId] FOREIGN KEY([HospitalId]) REFERENCES [dbo].[Hospitals] ([Id]) ON DELETE SET NULL;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                ALTER TABLE [dbo].[AppointmentSlots] DROP CONSTRAINT [FK_AppointmentSlots_Hospitals_HospitalId];
                ALTER TABLE [dbo].[BloodBatches] DROP CONSTRAINT [FK_BloodBatches_Hospitals_HospitalId];
                ALTER TABLE [dbo].[BloodDonations] DROP CONSTRAINT [FK_BloodDonations_Hospitals_TargetHospitalId];
                ALTER TABLE [dbo].[BloodDonations] DROP CONSTRAINT [FK_BloodDonations_Hospitals_VerifiedByHospitalId];
                ALTER TABLE [dbo].[BloodExchangeTransactions] DROP CONSTRAINT [FK_BloodExchangeTransactions_Hospitals_HospitalId];
                ALTER TABLE [dbo].[BloodInventories] DROP CONSTRAINT [FK_BloodInventories_Hospitals_HospitalId];
                ALTER TABLE [dbo].[BloodRequests] DROP CONSTRAINT [FK_BloodRequests_Hospitals_HospitalId];
                ALTER TABLE [dbo].[Campaigns] DROP CONSTRAINT [FK_Campaigns_Hospitals_HospitalId];
                ALTER TABLE [dbo].[DonationRequests] DROP CONSTRAINT [FK_DonationRequests_Hospitals_HospitalId];
                ALTER TABLE [dbo].[Users] DROP CONSTRAINT [FK_Users_Hospitals_HospitalId];

                CREATE TABLE [dbo].[Hospitals_Old] (
                    [Id] int NOT NULL IDENTITY(1, 1),
                    [Name] nvarchar(max) NOT NULL,
                    [Address] nvarchar(max) NOT NULL,
                    [PhoneNumber] nvarchar(max) NOT NULL,
                    [Email] nvarchar(max) NOT NULL,
                    [Latitude] float NOT NULL,
                    [Longitude] float NOT NULL,
                    [CreatedAt] datetime2 NOT NULL,
                    [UpdatedAt] datetime2 NULL,
                    [IsDeleted] bit NOT NULL,
                    [DeletedAt] datetime2 NULL,
                    [BedsCount] int NOT NULL CONSTRAINT [DF_Hospitals_Old_BedsCount] DEFAULT 0,
                    [City] nvarchar(100) NOT NULL CONSTRAINT [DF_Hospitals_Old_City] DEFAULT N'',
                    [FoundedYear] int NULL,
                    [Status] nvarchar(20) NOT NULL CONSTRAINT [DF_Hospitals_Old_Status] DEFAULT N'Approved',
                    CONSTRAINT [PK_Hospitals_Old] PRIMARY KEY ([Id])
                );

                SET IDENTITY_INSERT [dbo].[Hospitals_Old] ON;
                INSERT INTO [dbo].[Hospitals_Old] (
                    [Id], [Name], [Address], [PhoneNumber], [Email], [Latitude], [Longitude],
                    [CreatedAt], [UpdatedAt], [IsDeleted], [DeletedAt], [BedsCount], [City], [FoundedYear], [Status]
                )
                SELECT
                    [Id], [Name], [Address], [PhoneNumber], [Email], [Latitude], [Longitude],
                    [CreatedAt], [UpdatedAt], [IsDeleted], [DeletedAt], [BedsCount], [City], [FoundedYear], [Status]
                FROM [dbo].[Hospitals];
                SET IDENTITY_INSERT [dbo].[Hospitals_Old] OFF;

                DROP TABLE [dbo].[Hospitals];
                EXEC sp_rename N'dbo.Hospitals_Old', N'Hospitals';
                EXEC sp_rename N'dbo.PK_Hospitals_Old', N'PK_Hospitals', N'OBJECT';

                ALTER TABLE [dbo].[AppointmentSlots] WITH CHECK ADD CONSTRAINT [FK_AppointmentSlots_Hospitals_HospitalId] FOREIGN KEY([HospitalId]) REFERENCES [dbo].[Hospitals] ([Id]) ON DELETE CASCADE;
                ALTER TABLE [dbo].[BloodBatches] WITH CHECK ADD CONSTRAINT [FK_BloodBatches_Hospitals_HospitalId] FOREIGN KEY([HospitalId]) REFERENCES [dbo].[Hospitals] ([Id]);
                ALTER TABLE [dbo].[BloodDonations] WITH CHECK ADD CONSTRAINT [FK_BloodDonations_Hospitals_TargetHospitalId] FOREIGN KEY([TargetHospitalId]) REFERENCES [dbo].[Hospitals] ([Id]);
                ALTER TABLE [dbo].[BloodDonations] WITH CHECK ADD CONSTRAINT [FK_BloodDonations_Hospitals_VerifiedByHospitalId] FOREIGN KEY([VerifiedByHospitalId]) REFERENCES [dbo].[Hospitals] ([Id]) ON DELETE SET NULL;
                ALTER TABLE [dbo].[BloodExchangeTransactions] WITH CHECK ADD CONSTRAINT [FK_BloodExchangeTransactions_Hospitals_HospitalId] FOREIGN KEY([HospitalId]) REFERENCES [dbo].[Hospitals] ([Id]) ON DELETE CASCADE;
                ALTER TABLE [dbo].[BloodInventories] WITH CHECK ADD CONSTRAINT [FK_BloodInventories_Hospitals_HospitalId] FOREIGN KEY([HospitalId]) REFERENCES [dbo].[Hospitals] ([Id]) ON DELETE CASCADE;
                ALTER TABLE [dbo].[BloodRequests] WITH CHECK ADD CONSTRAINT [FK_BloodRequests_Hospitals_HospitalId] FOREIGN KEY([HospitalId]) REFERENCES [dbo].[Hospitals] ([Id]) ON DELETE CASCADE;
                ALTER TABLE [dbo].[Campaigns] WITH CHECK ADD CONSTRAINT [FK_Campaigns_Hospitals_HospitalId] FOREIGN KEY([HospitalId]) REFERENCES [dbo].[Hospitals] ([Id]) ON DELETE SET NULL;
                ALTER TABLE [dbo].[DonationRequests] WITH CHECK ADD CONSTRAINT [FK_DonationRequests_Hospitals_HospitalId] FOREIGN KEY([HospitalId]) REFERENCES [dbo].[Hospitals] ([Id]) ON DELETE SET NULL;
                ALTER TABLE [dbo].[Users] WITH CHECK ADD CONSTRAINT [FK_Users_Hospitals_HospitalId] FOREIGN KEY([HospitalId]) REFERENCES [dbo].[Hospitals] ([Id]) ON DELETE SET NULL;
                """);
        }
    }
}
