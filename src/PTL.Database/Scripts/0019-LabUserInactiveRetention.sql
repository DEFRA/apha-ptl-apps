-- Lab-user retention: the same 7-year inactivity rule the Customer and Participant passes of Remove Customer Data apply.
--
-- Lab users (tblLabUser, script 0012) had nothing to age: the only state is the per-lab link flag
-- tlnkLabUserParticipant.fldIsActive, with no date. This script
--   1. adds tlnkLabUserParticipant.fldInactiveDate, set when a link becomes inactive and cleared when it is made active
--      again (a save that leaves an inactive link inactive keeps the original date, so editing never restarts the clock);
--   2. backfills links that are ALREADY inactive with today's date - the real dates were never recorded, so their 7 years
--      start now (nothing existing is removed early);
--   3. adds spgInactiveLabUsers / spdInactiveLabUsers, called by the PTL.Lambda.RemoveCustomerData Lambda as a third pass
--      after Customers and Participants.
--
-- A lab user is eligible when they have at least one lab link, EVERY link is inactive, and the most recent link became
-- inactive 7 or more years ago (the date used is that most recent one). A lab user with any active link is never
-- eligible; a lab user with no link at all (never given access to a lab) is never eligible. Eligible lab users are
-- deleted together with their links - the same as the lab-user clean-up done for anonymised participants (script 0018).
--
-- Requires 0012 and 0015. Safe to re-run.
--
-- It also contains a ONE-OFF BACKFILL for participants anonymised BEFORE script 0018: the Lambda only revisits
-- participants that have not been anonymised yet (fldDataCleanedDate IS NULL), so 0018 alone would never reach them.
-- For every participant with fldDataCleanedDate set it clears fldSsoIdExt, deletes the lab-user links, and deletes the
-- lab users that this leaves with no lab (a lab user still linked to another lab is kept). Re-running finds nothing.

SET QUOTED_IDENTIFIER ON
SET ANSI_NULLS ON

GO

IF COL_LENGTH('dbo.tlnkLabUserParticipant', 'fldInactiveDate') IS NULL
BEGIN
	ALTER TABLE [dbo].[tlnkLabUserParticipant] ADD [fldInactiveDate] DATETIME2 NULL
END

GO

UPDATE [dbo].[tlnkLabUserParticipant]
SET [fldInactiveDate] = GETDATE()
WHERE [fldIsActive] = 0 AND [fldInactiveDate] IS NULL

GO

-- One-off backfill (see header). One transaction, so it is applied completely or not at all.
SET XACT_ABORT ON

BEGIN TRANSACTION

UPDATE tblParticipant
SET fldSsoIdExt = NULL
WHERE fldDataCleanedDate IS NOT NULL AND fldSsoIdExt IS NOT NULL

DECLARE @AffectedLabUsers TABLE (fldLabUserId UNIQUEIDENTIFIER NOT NULL)

DELETE m
OUTPUT deleted.fldLabUserId INTO @AffectedLabUsers (fldLabUserId)
FROM tlnkLabUserParticipant m
INNER JOIN tblParticipant p ON p.fldParticipantId = m.fldParticipantId
WHERE p.fldDataCleanedDate IS NOT NULL

DELETE u
FROM tblLabUser u
WHERE u.fldLabUserId IN (SELECT fldLabUserId FROM @AffectedLabUsers)
  AND NOT EXISTS (SELECT 1 FROM tlnkLabUserParticipant m WHERE m.fldLabUserId = u.fldLabUserId)

COMMIT TRANSACTION

GO

------------------------------------------------------------------------------------------------------------------------
-- Add a lab user to a lab. Unchanged from 0015 except that a link added as inactive gets its inactive date.
------------------------------------------------------------------------------------------------------------------------
CREATE OR ALTER PROCEDURE [dbo].[spiLabUserForParticipant]
	@ParticipantId uniqueidentifier,
	@Name nvarchar(255),
	@Email nvarchar(255),
	@IsActive bit
AS
BEGIN
	SET NOCOUNT ON;
	SET XACT_ABORT ON;

	DECLARE @LabUserId uniqueidentifier, @Outcome int

	-- vwExternalUser.Email is varchar, so compare as varchar to keep the lookups on the indexed columns.
	-- No transaction yet, so the refusal needs no rollback (the caller may already hold one of its own).
	IF EXISTS (SELECT 1 FROM vwExternalUser WHERE UserType <> 4 AND Email = CAST(@Email AS varchar(255)))
	BEGIN
		SELECT 4 AS Outcome, CAST(NULL AS uniqueidentifier) AS LabUserId
		RETURN
	END

	BEGIN TRANSACTION

	SELECT @LabUserId = fldLabUserId FROM tblLabUser WITH (UPDLOCK, HOLDLOCK) WHERE fldEmail = @Email

	IF @LabUserId IS NULL
	BEGIN
		SET @LabUserId = NEWID()
		-- fldSsoId is the legacy SSO identifier; new people never have one.
		INSERT INTO tblLabUser (fldLabUserId, fldName, fldEmail, fldSsoId) VALUES (@LabUserId, @Name, @Email, N'')
		SET @Outcome = 1
	END
	ELSE
		SET @Outcome = 2

	IF EXISTS (SELECT 1 FROM tlnkLabUserParticipant WHERE fldLabUserId = @LabUserId AND fldParticipantId = @ParticipantId)
		SET @Outcome = 3
	ELSE
		INSERT INTO tlnkLabUserParticipant (fldLabUserId, fldParticipantId, fldIsActive, fldInactiveDate)
		VALUES (@LabUserId, @ParticipantId, @IsActive, CASE WHEN @IsActive = 0 THEN GETDATE() END)

	COMMIT TRANSACTION

	SELECT @Outcome AS Outcome, @LabUserId AS LabUserId
END

GO

------------------------------------------------------------------------------------------------------------------------
-- Change a person's access to one lab and, when @ChangeDetails = 1, their name and email. Unchanged from 0015 except that
-- fldInactiveDate follows fldIsActive: set on the active -> inactive change, cleared on inactive -> active, and left as it
-- was when an inactive link is saved as inactive again (the right-hand sides below all read the row's pre-update values).
------------------------------------------------------------------------------------------------------------------------
CREATE OR ALTER PROCEDURE [dbo].[spuLabUserForParticipant]
	@ParticipantId uniqueidentifier,
	@LabUserId uniqueidentifier,
	@Name nvarchar(255),
	@Email nvarchar(255),
	@IsActive bit,
	@ChangeDetails bit
AS
BEGIN
	SET NOCOUNT ON;
	SET XACT_ABORT ON;

	DECLARE @LinkId uniqueidentifier, @CurrentEmail nvarchar(255), @Outcome int = 1, @EmailChanged bit = 0

	SELECT @LinkId = fldLabUserParticipantId
	FROM tlnkLabUserParticipant
	WHERE fldLabUserId = @LabUserId AND fldParticipantId = @ParticipantId

	IF @LinkId IS NULL
	BEGIN
		SELECT 0 AS Outcome
		RETURN
	END

	-- Every check comes before any change, so a refusal leaves nothing to roll back (the caller may already hold a
	-- transaction of its own, which a ROLLBACK here would also end).
	IF @ChangeDetails = 1
	BEGIN
		IF EXISTS (SELECT 1 FROM tlnkLabUserParticipant WHERE fldLabUserId = @LabUserId AND fldParticipantId <> @ParticipantId)
		BEGIN
			SELECT 3 AS Outcome
			RETURN
		END

		SELECT @CurrentEmail = fldEmail FROM tblLabUser WHERE fldLabUserId = @LabUserId

		IF @Email <> @CurrentEmail
		BEGIN
			IF EXISTS (SELECT 1 FROM tblLabUser WHERE fldEmail = @Email AND fldLabUserId <> @LabUserId)
			BEGIN
				SELECT 2 AS Outcome
				RETURN
			END

			IF EXISTS (SELECT 1 FROM vwExternalUser WHERE UserType <> 4 AND Email = CAST(@Email AS varchar(255)))
			BEGIN
				SELECT 4 AS Outcome
				RETURN
			END

			SET @EmailChanged = 1
			SET @Outcome = 5
		END
	END

	BEGIN TRANSACTION

	IF @ChangeDetails = 1
	BEGIN
		IF @EmailChanged = 1
		BEGIN
			UPDATE tblLabUser SET fldName = @Name, fldEmail = @Email, fldSsoIdExt = NULL WHERE fldLabUserId = @LabUserId
			UPDATE tlnkLabUserParticipant SET fldLoginInstructionsSent = 0, fldLoginInstructionsSentDate = NULL WHERE fldLabUserParticipantId = @LinkId
		END
		ELSE
			UPDATE tblLabUser SET fldName = @Name WHERE fldLabUserId = @LabUserId
	END

	UPDATE tlnkLabUserParticipant
	SET
		fldIsActive = @IsActive,
		fldInactiveDate = CASE
			WHEN @IsActive = 1 THEN NULL
			WHEN fldIsActive = 1 THEN GETDATE()
			ELSE fldInactiveDate
		END
	WHERE fldLabUserParticipantId = @LinkId

	COMMIT TRANSACTION

	SELECT @Outcome AS Outcome
END

GO

------------------------------------------------------------------------------------------------------------------------
-- Clean-up: the next batch of eligible lab users, in the shape the Lambda reads for Customers and Participants
-- (Id, InactiveDate, Identifier, Type). Type 3 = lab user. Identifier is left empty on purpose: a lab user's only
-- natural identifier is their email, which is personal data and is not copied into the clean-up logs.
------------------------------------------------------------------------------------------------------------------------
CREATE OR ALTER PROCEDURE [dbo].[spgInactiveLabUsers]
	@BatchSize INT,
	@ReferenceDate DATETIME,
	@ProcessedIds GuidIdTableType READONLY
AS
BEGIN
	SET NOCOUNT ON;

	DECLARE @SevenYearsAgoDate DATE = CAST(dbo.fnGetSevenYearsAgo(@ReferenceDate) AS date)

	SELECT TOP (@BatchSize)
		u.fldLabUserId AS Id,
		x.InactiveDate AS InactiveDate,
		CAST('' AS varchar(1)) AS Identifier,
		3 AS Type
	FROM
		tblLabUser u
		CROSS APPLY (
			SELECT
				-- ISNULL only avoids SQL Server's "NULL eliminated by an aggregate" warning: any link without a date is
				-- either active or undated, and both are excluded by the InactiveLinkCount = LinkCount condition below.
				MAX(ISNULL(m.fldInactiveDate, CONVERT(datetime2, '1900-01-01'))) AS InactiveDate,
				COUNT(*) AS LinkCount,
				SUM(CASE WHEN m.fldIsActive = 0 AND m.fldInactiveDate IS NOT NULL THEN 1 ELSE 0 END) AS InactiveLinkCount
			FROM tlnkLabUserParticipant m
			WHERE m.fldLabUserId = u.fldLabUserId
		) x
		LEFT JOIN @ProcessedIds p ON p.Id = u.fldLabUserId
	WHERE
		x.LinkCount > 0
		AND x.InactiveLinkCount = x.LinkCount
		AND CAST(x.InactiveDate AS date) <= @SevenYearsAgoDate
		AND p.Id IS NULL
	ORDER BY x.InactiveDate;
END

GO

------------------------------------------------------------------------------------------------------------------------
-- Clean-up: deletes the given lab users and their lab links. The full eligibility rule is checked again here, under
-- locks on the lab-user rows (the same lock spiLabUserForParticipant takes), so a lab user whose links changed between
-- the read above and this delete - given access again, or a new link added and removed - is left alone and simply not
-- counted. The cut-off is recomputed from today: anyone eligible as of the Lambda's reference date (today, or an
-- earlier test date) is eligible as of today, so this can only skip people, never delete extra ones.
-- @UpdatedCount = the number of lab users deleted.
------------------------------------------------------------------------------------------------------------------------
CREATE OR ALTER PROCEDURE [dbo].[spdInactiveLabUsers]
	@Ids GuidIdTableType READONLY,
	@UpdatedCount INT OUTPUT
AS
BEGIN
	SET NOCOUNT ON;

	DECLARE @SevenYearsAgoDate DATE = CAST(dbo.fnGetSevenYearsAgo(GETDATE()) AS date)
	DECLARE @Eligible TABLE (fldLabUserId UNIQUEIDENTIFIER NOT NULL PRIMARY KEY);

	INSERT INTO @Eligible (fldLabUserId)
	SELECT u.fldLabUserId
	FROM
		tblLabUser u WITH (UPDLOCK, HOLDLOCK)
		INNER JOIN @Ids i ON i.Id = u.fldLabUserId
		CROSS APPLY (
			SELECT
				MAX(ISNULL(m.fldInactiveDate, CONVERT(datetime2, '1900-01-01'))) AS InactiveDate,
				COUNT(*) AS LinkCount,
				SUM(CASE WHEN m.fldIsActive = 0 AND m.fldInactiveDate IS NOT NULL THEN 1 ELSE 0 END) AS InactiveLinkCount
			FROM tlnkLabUserParticipant m
			WHERE m.fldLabUserId = u.fldLabUserId
		) x
	WHERE
		x.LinkCount > 0
		AND x.InactiveLinkCount = x.LinkCount
		AND CAST(x.InactiveDate AS date) <= @SevenYearsAgoDate;

	DELETE m
	FROM tlnkLabUserParticipant m
	INNER JOIN @Eligible e ON e.fldLabUserId = m.fldLabUserId;

	DELETE u
	FROM tblLabUser u
	INNER JOIN @Eligible e ON e.fldLabUserId = u.fldLabUserId;

	SET @UpdatedCount = @@ROWCOUNT;
END

GO

GRANT EXECUTE ON [dbo].[spiLabUserForParticipant] TO [ProficiencyTestingInternalUser]
GO
GRANT EXECUTE ON [dbo].[spuLabUserForParticipant] TO [ProficiencyTestingInternalUser]
GO
GRANT EXECUTE ON [dbo].[spgInactiveLabUsers] TO [ProficiencyTestingInternalUser]
GO
GRANT EXECUTE ON [dbo].[spdInactiveLabUsers] TO [ProficiencyTestingInternalUser]
GO
