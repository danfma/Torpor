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
TORP0031 | Torpor.Mapping | Error | Self-reference or cycle of ManyToOne references
TORP0033 | Torpor.Mapping | Error | The OneToMany child is not mapped in this compilation
TORP0034 | Torpor.Mapping | Error | OneToMany has no Inverse
TORP0035 | Torpor.Mapping | Error | The OneToMany Inverse is not a ManyToOne of the child back to this entity
TORP0036 | Torpor.Mapping | Error | The OneToMany Cascade is not a constant of Cascade
TORP0037 | Torpor.Mapping | Error | Two collections name the same child back-reference
TORP0038 | Torpor.Mapping | Error | Invalid counter version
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
TORP0061 | Torpor.Mapping | Error | OneToMany has both Key and Inverse
TORP0062 | Torpor.Mapping | Error | A key-owning OneToMany must cascade All and DeleteOrphans
TORP0063 | Torpor.Mapping | Error | A child has more than one owner of its key
TORP0064 | Torpor.Mapping | Error | A [Flags] enum cannot be stored as text or as a native enum
TORP0065 | Torpor.Mapping | Error | Two enum members have the same value
TORP0066 | Torpor.Mapping | Error | The enum storage is declared twice
TORP0067 | Torpor.Mapping | Error | A ulong enum has no integer storage
TORP0068 | Torpor.Mapping | Error | The assembly names no reference type
TORP0069 | Torpor.Mapping | Error | The reference type does not have the shape Torpor reads
TORP0070 | Torpor.Mapping | Error | The reference type cannot be closed over the target and its key
TORP0071 | Torpor.Mapping | Warning | The union's constructors take states that are not nullable
TORP0072 | Torpor.Context | Error | The class cannot be a session context
TORP0073 | Torpor.Context | Error | The aggregate cannot have a repository
TORP0074 | Torpor.Context | Error | Two aggregates produce the same member or are the same entity
TORP0075 | Torpor.Context | Warning | The aggregate is a child of a cascading collection
TORP0076 | Torpor.Context | Error | The repository is of an entity that is not an aggregate
TORP0077 | Torpor.Context | Error | The method cannot be a repository query
TORP0078 | Torpor.Context | Error | The return type is not one a repository query produces
TORP0079 | Torpor.Context | Error | The query returns another entity than the one it reads
TORP0080 | Torpor.Context | Error | The parameter matches no mapped member, or not exactly one
TORP0081 | Torpor.Context | Error | The parameter's type does not compare with the member
TORP0082 | Torpor.Context | Error | The member cannot be compared
TORP0083 | Torpor.Context | Error | The SQL placeholder is malformed
TORP0084 | Torpor.Context | Error | The SQL placeholder names no mapped entity or alias
TORP0085 | Torpor.Context | Error | The entity has no such mapped member
TORP0086 | Torpor.Context | Error | The SQL names a parameter the method does not have
TORP0087 | Torpor.Context | Error | The parameter is not used by the query
TORP0088 | Torpor.Context | Error | The parameter is a type SQL cannot bind
TORP0089 | Torpor.Context | Error | The query has a syntax error
TORP0090 | Torpor.Context | Error | The query reads no repository of the context
TORP0091 | Torpor.Context | Error | The query names neither its range variable nor a parameter
TORP0092 | Torpor.Context | Error | The query uses a construct [Query] does not support
TORP0093 | Torpor.Context | Error | The query names no known SQL function
TORP0094 | Torpor.Context | Error | A function of the query takes other arguments
TORP0095 | Torpor.Context | Error | A [SqlFunction] declaration cannot be used
TORP0096 | Torpor.Context | Error | The name given to an aggregate's repository cannot be used
TORP0097 | Torpor.Context | Info | The partial method is not written as a repository query
TORP0098 | Torpor.Context | Error | The repository part is more accessible than what it exposes
TORP0099 | Torpor.Context | Error | The repository part cannot be generated
TORP0100 | Torpor.Context | Error | The member cannot replace a public instance generated member
TORP0101 | Torpor.Mapping | Error | The OneToMany OptimisticLock is not a constant
TORP0102 | Torpor.Mapping | Error | Invalid native enum type name
TORP0103 | Torpor.Mapping | Error | An enum member name cannot be used
TORP0104 | Torpor.Mapping | Error | The custom enum names cannot be read
TORP0105 | Torpor.Mapping | Error | A native enum label is too long
TORP0106 | Torpor.Mapping | Error | An enum with no members cannot be stored
TORP0107 | Torpor.Mapping | Error | The naming policy is not a value of EnumNaming
TORP0110 | Torpor.Mapping | Error | Invalid component identifier
TORP0111 | Torpor.Mapping | Error | Nullable component identifier leaf
TORP0112 | Torpor.Mapping | Error | Key column count differs from the key's leaves
TORP0113 | Torpor.Mapping | Error | Invalid composite column list
TORP0114 | Torpor.Mapping | Error | Shared key column has another type than the key's leaf
TORP0115 | Torpor.Mapping | Error | Every key column is shared
TORP0116 | Torpor.Mapping | Error | Column and Columns together
TORP0117 | Torpor.Mapping | Error | A shared column must be a key leaf
TORP0120 | Torpor.Mapping | Error | The member cannot be stored as jsonb
TORP0121 | Torpor.Mapping | Error | The jsonb metadata cannot be read
TORP0122 | Torpor.Mapping | Error | Invalid version converter provider type
TORP0123 | Torpor.Mapping | Error | Converted version is not a struct
TORP0135 | Torpor.Mapping | Error | The Mutable call cannot be read
TORP0136 | Torpor.Mapping | Warning | An immutable entity's collection never deletes orphans
TORP0150 | Torpor.Mapping | Error | Subclass mapping has no mapped root
TORP0151 | Torpor.Mapping | Error | Hierarchy root has no discriminator
TORP0152 | Torpor.Mapping | Error | Unsupported discriminator type
TORP0153 | Torpor.Mapping | Error | Subclass mapping lives in another assembly
TORP0154 | Torpor.Mapping | Error | Concrete hierarchy type omits DiscriminatorValue
TORP0155 | Torpor.Mapping | Error | Abstract hierarchy type calls DiscriminatorValue
TORP0156 | Torpor.Mapping | Error | Entity has conflicting hierarchy mappings
TORP0157 | Torpor.Mapping | Error | Subclass mapping calls a root-only setting
TORP0158 | Torpor.Mapping | Error | Duplicate column in TPH hierarchy
TORP0159 | Torpor.Mapping | Error | Hierarchy has more than one key-owning collection
TORP0160 | Torpor.Mapping | Error | Invalid discriminator value
TORP0161 | Torpor.Mapping | Error | Duplicate discriminator value
TORP0162 | Torpor.Mapping | Error | TPH hierarchy has no concrete mapped type
TORP0163 | Torpor.Mapping | Error | TPH hierarchy exceeds 255 concrete types
TORP0164 | Torpor.Mapping | Error | Repeated discriminator setting
TORP0165 | Torpor.Mapping | Error | Invalid discriminator enum storage
TORP0166 | Torpor.Mapping | Error | Many-to-many over a hierarchy not supported yet
TORP0167 | Torpor.Mapping | Error | Hierarchy columns that no concrete type stores
TORP0168 | Torpor.Mapping | Warning | Abstract subclass with no concrete type below it
TORP0169 | Torpor.Mapping | Error | Discriminator value the column cannot store
TORP0170 | Torpor.Mapping | Error | The ManyToMany target is not mapped in this compilation
TORP0171 | Torpor.Mapping | Error | Invalid ManyToMany join table
TORP0172 | Torpor.Mapping | Error | Invalid ManyToMany key columns
TORP0173 | Torpor.Mapping | Error | ManyToMany column count differs from the key's leaves
TORP0174 | Torpor.Mapping | Error | Duplicate ManyToMany join column
TORP0175 | Torpor.Mapping | Error | Shared ManyToMany join column has two types
TORP0176 | Torpor.Mapping | Error | ManyToMany join table collides with another table
TORP0177 | Torpor.Mapping | Error | The ManyToMany Inverse is not an owning ManyToMany of the target
TORP0178 | Torpor.Mapping | Error | Unsupported ManyToMany Cascade
TORP0179 | Torpor.Mapping | Error | Invalid ManyToMany OptimisticLock
TORP0180 | Torpor.Mapping | Error | Global-to-tenant ManyToMany
TORP0181 | Torpor.Mapping | Error | Invalid ManyToMany schema or tenant column
TORP0182 | Torpor.Mapping | Error | Duplicate ManyToMany mapping
TORP0183 | Torpor.Mapping | Error | The ManyToMany BatchSize is not a constant of at least 1
TORP0190 | Torpor.Mapping | Error | Invalid element collection field
TORP0191 | Torpor.Mapping | Error | Invalid element collection table
TORP0192 | Torpor.Mapping | Error | Element collection table collides with another table
TORP0193 | Torpor.Mapping | Error | Element collection type is nullable
TORP0194 | Torpor.Mapping | Error | Unsupported element collection type
TORP0195 | Torpor.Mapping | Error | Invalid element collection component
TORP0196 | Torpor.Mapping | Error | Disallowed modifier or leaf on element collection
TORP0197 | Torpor.Mapping | Error | Element collection must declare Element or Component
TORP0198 | Torpor.Mapping | Error | Invalid element collection column
TORP0199 | Torpor.Mapping | Error | Invalid element collection tenant column
TORP0200 | Torpor.Mapping | Warning | OptimisticLock has no effect on this owner
TORP0201 | Torpor.Mapping | Error | Element collection has no Key
TORP0202 | Torpor.Mapping | Error | Element collection mapping lambda cannot be read
TORP0210 | Torpor.Mapping | Info | JSON wire shape cannot be inferred statically
TORP0211 | Torpor.Mapping | Info | Static JsonTypeInfo metadata hides serializer options
TORP0212 | Torpor.Mapping | Info | JSON schema expansion stopped at cycle or limit
TORP0213 | Torpor.Mapping | Error | Invalid JSON serialization attribute argument
TORP0214 | Torpor.Mapping | Error | Nested JSON descriptor member conflicts
TORP0215 | Torpor.Mapping | Error | Duplicate JSON wire name
TORP0216 | Torpor.Mapping | Info | String enum cannot be queried statically
TORP0217 | Torpor.Mapping | Info | JSON type has polymorphic or extension members
TORP0218 | Torpor.Mapping | Info | JSON leaf type has no typed comparison descriptor
TORP0219 | Torpor.Mapping | Info | Default value omitted from JSON
TORP0230 | Torpor.Context | Warning | SQL drops the null rows that C# would keep
TORP0290 | Torpor.Context | Error | The selected column may be null
TORP0291 | Torpor.Context | Error | The type is not the selected column's
TORP0292 | Torpor.Context | Error | The 'new' of 'select' does not match the return type
