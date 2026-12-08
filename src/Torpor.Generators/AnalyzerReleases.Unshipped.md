; Unshipped analyzer release
; https://github.com/dotnet/roslyn-analyzers/blob/main/src/Microsoft.CodeAnalysis.Analyzers/ReleaseTrackingAnalyzers.Help.md

### New Rules

Rule ID | Category | Severity | Notes
--------|----------|----------|-------
TORP0001 | Torpor.Mapping | Error | Unsupported mapping statement
TORP0002 | Torpor.Mapping | Error | Mapping name must be a constant
TORP0003 | Torpor.Mapping | Error | Unsupported property selector
TORP0004 | Torpor.Mapping | Error | Incomplete mapping
TORP0005 | Torpor.Mapping | Error | Unsupported mapping constructor
TORP0006 | Torpor.Mapping | Error | Duplicate column
TORP0007 | Torpor.Mapping | Error | DeclaredOn type is not a base class
TORP0008 | Torpor.Mapping | Error | Duplicate member name
TORP0009 | Torpor.Mapping | Error | Invalid component
TORP0010 | Torpor.Mapping | Error | Unsupported mapping class
TORP0011 | Torpor.Mapping | Error | Invalid mapping name
TORP0012 | Torpor.Mapping | Error | Generated type conflicts with an existing type
TORP0013 | Torpor.Mapping | Error | Repeated mapping setting
TORP0014 | Torpor.Mapping | Error | Invalid member name
TORP0015 | Torpor.Mapping | Error | Component field mismatch
TORP0016 | Torpor.Mapping | Error | Unmapped component field
TORP0017 | Torpor.Mapping | Error | Type is not accessible to the generated code
TORP0018 | Torpor.Mapping | Error | Inherited property
TORP0019 | Torpor.Mapping | Error | Mapping name is empty or whitespace
TORP0020 | Torpor.Mapping | Error | Nullability is unknown
TORP0021 | Torpor.Mapping | Error | Nullable field needs the lifted converter
TORP0022 | Torpor.Mapping | Error | Unsupported identifier type
TORP0023 | Torpor.Mapping | Error | Entity mapped more than once
TORP0024 | Torpor.Mapping | Error | Field type would be boxed by dirty checking
TORP0025 | Torpor.Mapping | Error | Converter provider type is nullable
TORP0026 | Torpor.Mapping | Error | Columns differ only in letter case
TORP0028 | Torpor.Mapping | Error | The ManyToOne target is not mapped in this compilation
TORP0029 | Torpor.Mapping | Error | The ManyToOne identifier type is not the target's
TORP0030 | Torpor.Mapping | Error | The domain assembly has no usable generated LazyRef
TORP0031 | Torpor.Mapping | Error | Self-reference or cycle of ManyToOne references
TORP0033 | Torpor.Mapping | Error | The OneToMany child is not mapped in this compilation
TORP0034 | Torpor.Mapping | Error | OneToMany has no Inverse
TORP0035 | Torpor.Mapping | Error | The OneToMany Inverse is not a ManyToOne of the child back to this entity
TORP0036 | Torpor.Mapping | Error | The OneToMany Cascade is not a constant of Cascade
TORP0037 | Torpor.Mapping | Error | Two collections name the same child back-reference
TORP0038 | Torpor.Mapping | Error | The version is not a plain int or long
TORP0039 | Torpor.Mapping | Error | More than one Version
TORP0040 | Torpor.Mapping | Error | Generated column member conflicts
TORP0041 | Torpor.Mapping | Error | Invalid TenantId type or converter
TORP0042 | Torpor.Mapping | Error | More than one TenantId
TORP0043 | Torpor.Mapping | Error | Global-to-tenant association
TORP0044 | Torpor.Mapping | Error | More than one Schema
TORP0045 | Torpor.Projections | Error | AliasToBean type argument is not concrete
TORP0046 | Torpor.Projections | Error | AliasToBean is referenced without being called
TORP0047 | Torpor.Projections | Error | AliasToBean call cannot be intercepted
TORP0048 | Torpor.Projections | Error | Projected type is not accessible to the generated code
TORP0049 | Torpor.Projections | Error | Projected type is abstract
TORP0050 | Torpor.Projections | Error | Projected type has no public constructor
TORP0051 | Torpor.Projections | Error | Projected type is not a class
TORP0052 | Torpor.Projections | Error | Projected type has more than one candidate constructor
TORP0053 | Torpor.Projections | Error | Two members accept the same column name
TORP0054 | Torpor.Projections | Error | Member nullability is unknown
TORP0055 | Torpor.Projections | Error | Required member is not public
TORP0056 | Torpor.Mapping | Error | Invalid generated version
TORP0057 | Torpor.Mapping | Error | A system column is mapped as a writable column
TORP0058 | Torpor.Mapping | Error | The version Generated argument is not a constant of VersionGeneration
TORP0059 | Torpor.Mapping | Error | The OneToMany BatchSize is not a constant of at least 1
TORP0100 | Torpor.Context | Error | Aggregate is not mapped (session context spike)
TORP0101 | Torpor.Context | Error | Return type a repository query cannot produce (spike)
TORP0102 | Torpor.Context | Error | Query reads another entity than the method returns (spike)
TORP0103 | Torpor.Context | Error | Parameter matches no mapped member (spike)
TORP0104 | Torpor.Context | Error | Parameter type does not match the member (spike)
TORP0105 | Torpor.Context | Error | SQL placeholder names no entity (spike)
TORP0106 | Torpor.Context | Error | Unknown mapped member (spike)
TORP0107 | Torpor.Context | Error | Query parameter is not a method parameter (spike)
TORP0108 | Torpor.Context | Error | Method parameter not used by the query (spike)
TORP0109 | Torpor.Context | Error | Query syntax error (spike)
TORP0110 | Torpor.Context | Error | Query source is not a repository of the context (spike)
TORP0111 | Torpor.Context | Error | A component is compared as a whole (spike)
TORP0112 | Torpor.Context | Error | SQL placeholder syntax error (spike)
TORP0113 | Torpor.Context | Error | Member cannot be queried (spike)
TORP0114 | Torpor.Context | Error | Identifier is neither the range variable nor a parameter (spike)
TORP0115 | Torpor.Context | Error | Query construct the criteria runtime cannot run (spike)
TORP0116 | Torpor.Context | Error | Unknown SQL function (spike)
TORP0117 | Torpor.Context | Error | Wrong number of function arguments (spike)
