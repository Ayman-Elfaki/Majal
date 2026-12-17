namespace EShop.Modules.Orders.Entities;

/// <summary>
/// Base payment method. Plain <c>[Entity]</c> (not an aggregate) with two derived payment types below.
/// </summary>
[Entity]
public abstract partial class PaymentMethod;

public class CreditCardPayment : PaymentMethod
{
    public string CardholderName { get; private init; } = string.Empty;
    public string Last4Digits { get; private init; } = string.Empty;

    public static CreditCardPayment Create(string cardholderName, string last4Digits) =>
        new() { CardholderName = cardholderName, Last4Digits = last4Digits };
}

public class PayPalPayment : PaymentMethod
{
    public string PayerEmail { get; private init; } = string.Empty;

    public static PayPalPayment Create(string payerEmail) => new() { PayerEmail = payerEmail };
}
