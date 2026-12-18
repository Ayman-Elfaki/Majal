namespace EShop.Modules.Orders.Entities;

/// <summary>
/// How an order is paid: a C# 15 union of two records. Majal's union convention stores it on the order as one JSON
/// column tagged with its case (<c>{"$case":"CreditCardPayment","value":{...}}</c>), so there is no payment table,
/// no discriminator to configure and no join to load it, and a <c>switch</c> over it must name every case.
/// </summary>
public union PaymentMethod(CreditCardPayment, PayPalPayment);

public sealed record CreditCardPayment(string CardholderName, string Last4Digits)
{
    public static CreditCardPayment Create(string cardholderName, string last4Digits) => new(cardholderName, last4Digits);
}

public sealed record PayPalPayment(string PayerEmail)
{
    public static PayPalPayment Create(string payerEmail) => new(payerEmail);
}
