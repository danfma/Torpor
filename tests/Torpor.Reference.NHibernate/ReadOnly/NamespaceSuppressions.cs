using System.Diagnostics.CodeAnalysis;

// The folder is the one ADR-0032's test plan names; its namespace follows the folder, as everywhere
// in this project, and no consumer in another language ever references this test executable.
[assembly: SuppressMessage(
    "Naming",
    "CA1716:Identifiers should not match keywords",
    Scope = "namespace",
    Target = "~N:Torpor.NHibernateReference.ReadOnly",
    Justification = "A test executable's namespace, named after ADR-0032's folder."
)]
