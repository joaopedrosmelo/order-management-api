using FluentValidation;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using OrderManagement.Application.Abstractions;
using OrderManagement.Application.Orders.CancelOrder;
using OrderManagement.Application.Orders.CreateOrder;
using OrderManagement.Application.Orders.Events;
using OrderManagement.Application.Orders.Queries;
using OrderManagement.Domain.Orders;

namespace OrderManagement.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        services.TryAddSingleton(TimeProvider.System);

        services.AddValidatorsFromAssembly(typeof(DependencyInjection).Assembly, ServiceLifetime.Singleton);

        // Commands
        services.AddScoped<CreateOrderHandler>();
        services.AddScoped<CancelOrderHandler>();

        // Queries
        services.AddScoped<GetOrderByIdHandler>();
        services.AddScoped<ListCustomerOrdersHandler>();

        // Asynchronous event handlers (dispatched by the outbox processor)
        services.AddScoped<IDomainEventHandler<OrderCreatedEvent>, ProcessOrderOnOrderCreated>();

        return services;
    }
}
