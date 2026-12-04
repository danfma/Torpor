using System;
using System.Collections;
using System.Data.Common;

namespace Torpor.Samples.Tests.Contract;

/// <summary>
/// A parameter collection no driver ever reads: it only pairs with a test binder in a parameter
/// sink, and the binder records what it is given. Every collection member throws, unless a
/// derived fake overrides it.
/// </summary>
internal class InertParameters : DbParameterCollection
{
    public override int Count => throw new NotSupportedException();

    public override object SyncRoot => throw new NotSupportedException();

    public override int Add(object value) => throw new NotSupportedException();

    public override void AddRange(Array values) => throw new NotSupportedException();

    public override void Clear() => throw new NotSupportedException();

    public override bool Contains(object value) => throw new NotSupportedException();

    public override bool Contains(string value) => throw new NotSupportedException();

    public override void CopyTo(Array array, int index) => throw new NotSupportedException();

    public override IEnumerator GetEnumerator() => throw new NotSupportedException();

    public override int IndexOf(object value) => throw new NotSupportedException();

    public override int IndexOf(string parameterName) => throw new NotSupportedException();

    public override void Insert(int index, object value) => throw new NotSupportedException();

    public override void Remove(object value) => throw new NotSupportedException();

    public override void RemoveAt(int index) => throw new NotSupportedException();

    public override void RemoveAt(string parameterName) => throw new NotSupportedException();

    protected override DbParameter GetParameter(int index) => throw new NotSupportedException();

    protected override DbParameter GetParameter(string parameterName) =>
        throw new NotSupportedException();

    protected override void SetParameter(int index, DbParameter value) =>
        throw new NotSupportedException();

    protected override void SetParameter(string parameterName, DbParameter value) =>
        throw new NotSupportedException();
}
