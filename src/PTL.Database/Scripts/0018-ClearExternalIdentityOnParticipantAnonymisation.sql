-- Extends the 7-year inactive-participant anonymisation (spdInactiveParticipantData, run every 2 hours by the
-- PTL.Lambda.RemoveCustomerData Lambda) to the identity data the new platform introduced. The legacy procedure
-- (20250317_SpdInactiveParticipantData.sql) only knew the old fldSsoId, so after anonymisation:
--   * tblParticipant.fldSsoIdExt (the CIDM / One Login contact id, script 0001) was left on the row, and
--   * the lab users of the lab (tblLabUser / tlnkLabUserParticipant, scripts 0012 and 0015) kept their name, email and
--     CIDM id indefinitely.
--
-- What it does, per call, in the caller's transaction:
--   1. Anonymises the participant rows as before and also clears fldSsoIdExt. Only the rows in @Ids are touched, so the
--      same person's CIDM id stays on their other, still-active lab rows (one contact can be on several participants).
--   2. Deletes the lab-user links (tlnkLabUserParticipant) of those participants.
--   3. Deletes a lab user (tblLabUser) only when that left them with no lab at all. A lab user who is still linked to
--      another lab is kept; a lab user who never had a link (created, not yet linked) is never touched.
--
-- @UpdatedCount is still the number of participant rows anonymised. Requires 0012 (tblLabUser, tlnkLabUserParticipant,
-- fldSsoIdExt) to have been applied. Safe to re-run (CREATE OR ALTER).

-- Updating a table that has a filtered index (fldSsoIdExt) fails when QUOTED_IDENTIFIER is OFF, and a procedure keeps
-- the setting it was created with - which is sqlcmd's default (OFF) unless run with -I.
SET QUOTED_IDENTIFIER ON
SET ANSI_NULLS ON

GO

CREATE OR ALTER PROCEDURE [dbo].[spdInactiveParticipantData]
    @Ids GuidIdTableType READONLY,
    @UpdatedCount INT OUTPUT
AS
BEGIN
    SET NOCOUNT ON;

    UPDATE tblParticipant
    SET
        fldContactName = '',
        fldOrganisation = '',
        fldAddress1 = '',
        fldAddress2 = '',
        fldAddress3 = '',
        fldAddress4 = '',
        fldAddress5 = '',
        fldCountryId = '00000000-0000-0000-0000-000000000000',
        fldTelephone = '',
        fldFax = '',
        fldEmail = '',
        fldEmail2 = '',
        fldDataCleanedDate = GETDATE(),
        fldSsoId = '00000000-0000-0000-0000-000000000000',
        fldSsoIdExt = NULL
    FROM tblParticipant p
    INNER JOIN @Ids i ON i.Id = p.fldParticipantId;

    SET @UpdatedCount = @@ROWCOUNT;

    -- Remember who was linked before the links go, so only those people are considered for deletion.
    DECLARE @AffectedLabUsers TABLE (fldLabUserId UNIQUEIDENTIFIER NOT NULL);

    DELETE m
    OUTPUT deleted.fldLabUserId INTO @AffectedLabUsers (fldLabUserId)
    FROM tlnkLabUserParticipant m
    INNER JOIN @Ids i ON i.Id = m.fldParticipantId;

    DELETE u
    FROM tblLabUser u
    WHERE u.fldLabUserId IN (SELECT fldLabUserId FROM @AffectedLabUsers)
      AND NOT EXISTS (SELECT 1 FROM tlnkLabUserParticipant m WHERE m.fldLabUserId = u.fldLabUserId);
END

GO

GRANT EXECUTE ON [dbo].[spdInactiveParticipantData] TO [ProficiencyTestingInternalUser]
