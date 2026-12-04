/* Migration 30 - (1) the "GCash" payment method becomes the general "E-Wallet" method,
   (2) promo discount limits per number of services become owner-editable policies.
   Non-destructive and safe to rerun: existing GCash payments are relabelled, not removed. */

DECLARE @paymentsCheck SYSNAME;
SELECT TOP 1 @paymentsCheck = cc.name FROM sys.check_constraints cc
WHERE cc.parent_object_id = OBJECT_ID('dbo.Payments') AND cc.definition LIKE '%GCash%';
IF @paymentsCheck IS NOT NULL EXEC('ALTER TABLE dbo.Payments DROP CONSTRAINT [' + @paymentsCheck + ']');
GO
UPDATE dbo.Payments SET payment_method = 'E-Wallet' WHERE payment_method = 'GCash';
GO
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = 'CK_Payments_Method_v30')
    ALTER TABLE dbo.Payments ADD CONSTRAINT CK_Payments_Method_v30
        CHECK (payment_method IN ('Cash','E-Wallet','Bank Transfer'));
GO

DECLARE @visitsCheck SYSNAME;
SELECT TOP 1 @visitsCheck = cc.name FROM sys.check_constraints cc
WHERE cc.parent_object_id = OBJECT_ID('dbo.InstantServiceVisits') AND cc.definition LIKE '%GCash%';
IF @visitsCheck IS NOT NULL EXEC('ALTER TABLE dbo.InstantServiceVisits DROP CONSTRAINT [' + @visitsCheck + ']');
GO
UPDATE dbo.InstantServiceVisits SET payment_method = 'E-Wallet' WHERE payment_method = 'GCash';
GO
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = 'CK_InstantServiceVisits_Method_v30')
    ALTER TABLE dbo.InstantServiceVisits ADD CONSTRAINT CK_InstantServiceVisits_Method_v30
        CHECK (payment_method IN ('Cash','E-Wallet','Bank Transfer'));
GO

/* Default discount range (percent) for a promo of 1, 2 or 3 services. */
INSERT dbo.PostDefensePolicies(policy_key, int_value, explanation)
SELECT src.policy_key, src.int_value, src.explanation
FROM (VALUES
    ('PromoMinDiscount1', 10, 'Lowest promo discount (%) for a 1-service promotion.'),
    ('PromoMaxDiscount1', 20, 'Highest promo discount (%) for a 1-service promotion.'),
    ('PromoMinDiscount2', 20, 'Lowest promo discount (%) for a 2-service promotion.'),
    ('PromoMaxDiscount2', 30, 'Highest promo discount (%) for a 2-service promotion.'),
    ('PromoMinDiscount3', 30, 'Lowest promo discount (%) for a 3-service promotion.'),
    ('PromoMaxDiscount3', 50, 'Highest promo discount (%) for a 3-service promotion.')
) src(policy_key, int_value, explanation)
WHERE NOT EXISTS (SELECT 1 FROM dbo.PostDefensePolicies p WHERE p.policy_key = src.policy_key);
GO
