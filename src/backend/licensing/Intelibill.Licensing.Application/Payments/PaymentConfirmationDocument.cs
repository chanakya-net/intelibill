namespace Intelibill.Licensing.Application.Payments;

public sealed record PaymentConfirmationDocument(byte[] Content, string? Reference);
