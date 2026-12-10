using Microsoft.Extensions.DependencyInjection;
using Zatyshok.Domain.Common;
using Zatyshok.Domain.Modules.Audit.Contracts;
using Zatyshok.Domain.Modules.Billing;
using Zatyshok.Domain.Modules.Billing.Contracts;
using Zatyshok.Domain.Modules.Bookings.Events;
using Zatyshok.Infrastructure.Common;

namespace Zatyshok.Infrastructure.Modules.Billing;

/// <summary>Services of the module «Розрахунки» (table 9.6): invoices, their lines and payments.</summary>
public static class BillingModule
{
    public static IServiceCollection AddBillingModule(this IServiceCollection services)
    {
        services.AddScoped<InvoiceService>();
        services.AddScoped<IInvoiceLedger, InvoiceLedger>();

        // Table 9.7: the invoice of a prepaid booking follows its nights.
        services.AddScoped<IDomainEventHandler<BookingChanged>, InvoiceNightsSync>();

        // FR-04, UC-18 A2: payments, lines, voids and closing go to the audit log. An invoice knows its booking, not the
        // hotel; the services that load the booking remember its hotel for the entries.
        services.AddSingleton(AuditedEntity.Of<Invoice>((invoice, scope) => scope.GetRequiredService<KnownHotels>().Find(invoice.BookingId)));
        services.AddSingleton(AuditedEntity.Of<InvoiceItem>((item, scope) => scope.GetRequiredService<KnownHotels>().Find(item.InvoiceId)));
        services.AddSingleton(AuditedEntity.Of<Payment>((payment, scope) => scope.GetRequiredService<KnownHotels>().Find(payment.InvoiceId)));
        return services;
    }
}
