using System;
using System.Data.Common;
using Torpor.Sql.Binding;

namespace Torpor.Tests.Sessions.Inheritance;

// The column-array binders of the hierarchies, for the types that can go as one statement.
internal sealed partial class PaymentPersistence
{
    public static ColumnSliceLease BindUpdateSlicesFor(
        byte typeTag,
        ReadOnlySpan<Payment> entities,
        Guid? tenant,
        DbParameterCollection parameters,
        IColumnArrayBinder binder
    )
    {
        var count = entities.Length;
        var rentals = new ColumnSliceRentals(sliceCount: 6, rowCount: count);
        var amounts = rentals.Rent<decimal>(count);
        var texts = rentals.Rent<string>(count);
        var installments = rentals.Rent<int>(count);
        var nextVersions = rentals.Rent<int>(count);
        var ids = rentals.Rent<Guid>(count);
        var versions = rentals.Rent<int>(count);

        for (var i = 0; i < count; i++)
        {
            var entity = entities[i];

            if (!IsInstanceOfTag(entity, typeTag))
            {
                throw new InvalidOperationException(
                    $"Entity '{entity.GetType().Name}' does not match type tag {typeTag}."
                );
            }

            amounts[i] = entity.Amount;
            texts[i] = entity is WirePayment wire ? wire.Iban : ((CardPayment)entity).LastFour;
            installments[i] = entity is CreditCardPayment credit ? credit.Installments : 0;
            nextVersions[i] = entity.Version + 1;
            ids[i] = entity.Id;
            versions[i] = entity.Version;
        }

        binder.AddSlice(parameters, new ArraySegment<decimal>(amounts, 0, count));
        binder.AddSlice(parameters, new ArraySegment<string>(texts, 0, count));

        if (typeTag == PaymentDiscriminator.CreditCardTag)
        {
            binder.AddSlice(parameters, new ArraySegment<int>(installments, 0, count));
        }

        binder.AddSlice(parameters, new ArraySegment<int>(nextVersions, 0, count));
        binder.AddSlice(parameters, new ArraySegment<Guid>(ids, 0, count));
        binder.AddSlice(parameters, new ArraySegment<int>(versions, 0, count));

        return rentals.BuildLease();
    }
}

internal sealed partial class ScopedVoucherPersistence
{
    public static bool SupportsUpdateSlicesFor(byte typeTag) => true;

    public static ColumnSliceLease BindUpdateSlicesFor(
        byte typeTag,
        ReadOnlySpan<ScopedVoucher> entities,
        Guid? tenant,
        DbParameterCollection parameters,
        IColumnArrayBinder binder
    )
    {
        var count = entities.Length;
        var rentals = new ColumnSliceRentals(sliceCount: 5, rowCount: count);
        var amounts = rentals.Rent<decimal>(count);
        var texts = rentals.Rent<string>(count);
        var nextVersions = rentals.Rent<int>(count);
        var codes = rentals.Rent<string>(count);
        var versions = rentals.Rent<int>(count);

        for (var i = 0; i < count; i++)
        {
            var entity = entities[i];

            amounts[i] = entity.Amount;

            texts[i] = entity is GiftVoucher gift
                ? gift.Recipient
                : ((PromoVoucher)entity).Campaign;

            nextVersions[i] = entity.Version + 1;
            codes[i] = entity.Code;
            versions[i] = entity.Version;
        }

        binder.AddSlice(parameters, new ArraySegment<decimal>(amounts, 0, count));
        binder.AddSlice(parameters, new ArraySegment<string>(texts, 0, count));
        binder.AddSlice(parameters, new ArraySegment<int>(nextVersions, 0, count));
        binder.AddSlice(parameters, new ArraySegment<string>(codes, 0, count));
        binder.AddSlice(parameters, new ArraySegment<int>(versions, 0, count));

        return rentals.BuildLease();
    }
}
