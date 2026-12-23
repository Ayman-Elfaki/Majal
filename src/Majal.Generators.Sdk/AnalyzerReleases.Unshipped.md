### New Rules

Rule ID | Category | Severity | Notes
--------|----------|----------|-------
MJ100 | Majal | Error | Type must be partial
MJ101 | Majal | Error | Aggregate must be closed or sealed
MJ102 | Majal | Error | Aggregate property can be set from outside
MJ103 | Majal | Error | Aggregate has no id
MJ104 | Majal | Error | States share a property name with different types
MJ105 | Majal | Error | State must be a sealed record of its aggregate
MJ106 | Majal | Error | State name used twice
MJ107 | Majal | Error | Decision method is not marked
MJ108 | Majal | Error | Marker on the wrong kind of method
MJ109 | Majal | Error | Name is taken by the generated part
MJ110 | Majal | Error | Aggregate holds data that can change or cannot be stored
MJ111 | Majal | Error | Aggregate field is not stored
MJ112 | Majal | Error | Decision made without checking invariants
MJ113 | Majal | Error | Identity of an aggregate changed
MJ114 | Majal | Error | Decision is ignored
MJ115 | Majal | Error | Switch forgets a case
MJ116 | Majal | Error | Row is written behind the aggregate's back
MJ117 | Majal | Error | Marked method has the wrong signature
MJ118 | Majal | Error | Attribute has no effect here
MJ119 | Majal | Error | Method returns a state without a decision
MJ120 | Majal | Error | Entity has the wrong shape
MJ121 | Majal | Error | Entities are held the wrong way
MJ122 | Majal | Error | Entity is held twice
MJ123 | Majal | Warning | Event is not handled
MJ124 | Majal | Error | Domain service takes infrastructure
MJ125 | Majal | Error | Service cannot be registered
MJ127 | Majal | Error | Port has two adapters
MJ128 | Majal | Error | Scope key is in the wrong place
MJ129 | Majal | Error | Property cannot be unique
MJ150 | Majal | Hidden | Type can be made partial
MJ200 | Majal | Error | Value type has the wrong shape
MJ201 | Majal | Error | Id without a value
MJ300 | Majal | Error | Feature has no single handler
MJ301 | Majal | Error | Endpoint does not say who may use it
MJ302 | Majal | Error | [Load] needs an aggregate
MJ303 | Majal | Error | Cannot tell which id to load
MJ304 | Majal | Error | Request must be a positional record
MJ305 | Majal | Error | GET changes something
MJ306 | Majal | Error | Two endpoints answer the same request
MJ307 | Majal | Error | Route parameter is not read
MJ308 | Majal | Error | Endpoint is both public and guarded
MJ309 | Majal | Error | Feature has several triggers
MJ310 | Majal | Error | Cannot tell which version to check
MJ311 | Majal | Error | Policy has nothing to decide about
MJ312 | Majal | Error | Two features have one name
MJ313 | Majal | Error | Policy decides about something that is not an aggregate
MJ314 | Majal | Error | Job input is not a record
MJ315 | Majal | Error | Input cannot wait in a queue
MJ316 | Majal | Error | Job cannot run on its schedule
MJ317 | Majal | Error | GET asks for work in the background
MJ318 | Majal | Error | Specification does not fit
MJ319 | Majal | Error | List is loaded without a limit
MJ400 | Majal | Error | Not in any module
MJ401 | Majal | Error | Two modules own one namespace
MJ402 | Majal | Error | Two modules have one name
MJ403 | Majal | Error | Module uses another without saying so
MJ404 | Majal | Error | Type is private to its module
MJ405 | Majal | Error | Modules depend on each other
MJ500 | Majal | Error | Workflow has no states
MJ501 | Majal | Error | Step has the wrong shape
MJ502 | Majal | Error | Cannot tell which workflow an event is about
MJ503 | Majal | Error | Event is followed in two ways
MJ504 | Majal | Error | Two steps for one thing
MJ505 | Majal | Error | Timeout makes no sense
MJ506 | Majal | Error | State does not say what an event means
MJ507 | Majal | Warning | Workflow may wait forever
