using Intelibill.Domain.Enums;
using static Intelibill.Licensing.Integration.Tests.AccessStatusFixture;

namespace Intelibill.Licensing.Integration.Tests;

public sealed partial class ShopTrialTests
{
    [Fact]
    public async Task TermReferenceCollisionRetriesTheTrialInsertWithoutCreatingAnotherTrial()
    {
        await using var fixture = await ShopTrialFixture.StartAsync(database);
        var owner = await SignInAsync(fixture.Hosts, ShopRole.Owner);
        var account = await CreateAccountAsync(owner.Client);
        await fixture.LinkAsync(account, owner.UserId, owner);

        var db = fixture.LicensingOwner;
        await LicensingPostgreSqlFixture.ExecuteAsync(db, """
            ALTER TABLE public.subscription_coverage_terms ALTER COLUMN business_reference SET DEFAULT 'TRM-0000-0000';
            """);
        await ShopAffiliationTests.SeedTermAsync(db, account, ShopTrialFixture.Start.AddDays(-30), ShopTrialFixture.Start.AddDays(-1));
        await LicensingPostgreSqlFixture.ExecuteAsync(db, """
            CREATE SEQUENCE public.test_term_reference_attempt;
            CREATE SEQUENCE public.test_term_reference_transaction;
            GRANT USAGE ON SEQUENCE public.test_term_reference_attempt TO licensing_runtime;
            GRANT SELECT, UPDATE ON SEQUENCE public.test_term_reference_transaction TO licensing_runtime;
            CREATE FUNCTION public.test_term_reference() RETURNS text LANGUAGE plpgsql AS $$
            BEGIN
                IF nextval('public.test_term_reference_attempt') = 1 THEN
                    PERFORM setval('public.test_term_reference_transaction', txid_current());
                    RETURN 'TRM-0000-0000';
                END IF;
                IF txid_current() <> (SELECT last_value FROM public.test_term_reference_transaction) THEN
                    RETURN 'TRM-0000-0000';
                END IF;
                RETURN public.random_billing_reference('TRM');
            END $$;
            ALTER TABLE public.subscription_coverage_terms ALTER COLUMN business_reference
                SET DEFAULT public.test_term_reference();
            """);
        try
        {
            var applied = await StartAndWaitAsync(owner, fixture.Accept());
            Assert.Equal("Applied", applied.Status);
            Assert.Equal(1L, await fixture.CountAsync("trial_history"));
            Assert.Equal(2L, await fixture.CountAsync("subscription_coverage_terms"));
            Assert.Equal(2L, await LicensingPostgreSqlFixture.ReadScalarAsync(db,
                "SELECT last_value FROM public.test_term_reference_attempt"));
        }
        finally
        {
            await LicensingPostgreSqlFixture.ExecuteAsync(db, """
                ALTER TABLE public.subscription_coverage_terms ALTER COLUMN business_reference
                    SET DEFAULT public.random_billing_reference('TRM');
                DROP FUNCTION public.test_term_reference();
                DROP SEQUENCE public.test_term_reference_attempt, public.test_term_reference_transaction;
                """);
        }
    }
}
