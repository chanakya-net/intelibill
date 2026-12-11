using Intelibill.Licensing.Domain.Entities;
using Intelibill.Licensing.Domain.Policies;
using Intelibill.Licensing.Domain.ValueObjects;
using Intelibill.Licensing.Infrastructure.Data;
using Intelibill.Licensing.Infrastructure.Data.Records;
using Intelibill.Licensing.Infrastructure.Status;
using Intelibill.Shared.Web.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Intelibill.Licensing.Infrastructure.Notifications;

internal sealed partial class NotificationEmailDeliveryStore
{

    private static NotificationEmailEventRecord CreateNotificationEmailEventRecordForRecord(
        DeliveryRow delivery,
        NotificationEmailEvent change) =>
        new NotificationEmailEventRecord
        {

            Id = Guid.NewGuid(),
            DeliveryId = delivery.Id,
            AccountId = delivery.AccountId,
            Attempt = change.Attempt,
            State = change.State,
            Reason = change.Reason,
            RecordedAt = change.RecordedAt,
        };
}
