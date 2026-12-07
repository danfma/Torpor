using System;
using System.Data.Common;
using System.Globalization;

namespace Torpor.Sessions.Queries;

/// <summary>Reads COUNT(*) across providers returning Int32 or Int64.</summary>
internal struct CountRows : IMaterializer<long>
{
    private long _value;

    public readonly long Result => _value;

    public readonly void Begin(DbDataReader reader) { }

    public bool Take(DbDataReader reader)
    {
        _value = Convert.ToInt64(reader.GetValue(0), CultureInfo.InvariantCulture);

        return false;
    }
}
