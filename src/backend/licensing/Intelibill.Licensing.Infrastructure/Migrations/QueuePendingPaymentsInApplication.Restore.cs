namespace Intelibill.Licensing.Infrastructure.Migrations;

public partial class QueuePendingPaymentsInApplication
{
    /// <summary>
    /// The baseline queue trigger, verbatim from <c>20261127074702_Baseline.sql</c>, recreated only by <c>Down</c>.
    /// </summary>
    private const string RestoreBaselineTriggers = """
            CREATE FUNCTION public.queue_pending_payment() RETURNS trigger
                LANGUAGE plpgsql SECURITY DEFINER
                SET search_path TO 'pg_catalog'
                AS $$
            BEGIN
                INSERT INTO public.pending_payment_attempts (attempt_id, account_id, next_attempt_at)
                VALUES (NEW.attempt_id, NEW.account_id, NEW.created_at + interval '30 seconds');
                RETURN NEW;
            END $$;

            CREATE TRIGGER queue_pending_payment AFTER INSERT ON public.payment_attempts FOR EACH ROW EXECUTE FUNCTION public.queue_pending_payment();

            REVOKE ALL ON FUNCTION public.queue_pending_payment() FROM PUBLIC;
        """;
}
