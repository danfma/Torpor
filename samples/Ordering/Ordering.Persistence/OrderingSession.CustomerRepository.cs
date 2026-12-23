using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Ordering.Domain.Customers;
using Torpor.Contexts;

namespace Ordering.Persistence;

public sealed partial class OrderingSession
{
    public sealed partial class CustomerRepository
    {
        /// <summary>The customers with a name, whatever the case it was written or searched in.</summary>
        public ValueTask<IList<Customer>> Named(
            string name,
            CancellationToken cancellationToken = default
        )
        {
            ArgumentNullException.ThrowIfNull(name);

            return NamedInLowerCase(name.ToLowerInvariant(), cancellationToken);
        }

        [Query("from c in Customers where lower(c.Name) == name orderby c.Id select c")]
        private partial ValueTask<IList<Customer>> NamedInLowerCase(
            string name,
            CancellationToken cancellationToken
        );
    }
}
