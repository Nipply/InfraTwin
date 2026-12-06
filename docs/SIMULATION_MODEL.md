# Simulation model

InfraTwin evaluates the topology's declared relationships and manual failures. It operates entirely on virtual infrastructure.

## Three independent views

| View | Values | Meaning |
| --- | --- | --- |
| Operation | Online, Degraded, Offline | Whether the device or component itself operates. Manual failure starts here. Hosting and legacy edges can propagate operational impacts. Capacity can degrade an operating component. |
| Service | Available, Partially available, Unavailable, Unknown | Whether the component can provide its modeled function. An operating component can lose service through a dependency or quorum requirement. Unknown is reserved for future components without a defined function. |
| Network access | Reachable, Unreachable, Unknown | Whether a live route exists from an internal or external origin. Unknown means that the context has no origin in this model. |

## Relationship semantics

| Type | Effect |
| --- | --- |
| Required service | The consumer's service inherits the provider's service severity. |
| Optional service | A partial or unavailable provider can make the consumer partially available. |
| Network link | Carries graph traffic between operating endpoints. An edge can be one-way or two-way and carry internal, external or both traffic contexts. |
| External service | The consumer requires the provider's service plus a modeled route from consumer to provider using internal traffic rules. |
| Hosting | The guest inherits offline or degraded operation from its host. |
| Legacy required / optional | Migrated v1 edges retain operational propagation. Legacy optional caps severity at Degraded. |
| Group member | Membership contributes through a group threshold to its owner. Members are evaluated independently and can join multiple groups. |

The engine seeds manual failures, evaluates operational propagation, traverses network paths and resolves functional service state and group thresholds. State only worsens within each pass and there are finitely many states. Re-evaluation starts from the current fault set. Cycles without an initiating failure or other constraint stay available. A route can cross a component only when it operates and forwards traffic, or begins at that component.

Expected access flags control which absent paths count as connectivity incidents and which endpoints contribute to coverage. Reachability itself is calculated for every component. A network link does not change operation. Ordinary functional dependencies do not require a modeled transport path. Use an external service relationship where the route is part of the service requirement. Context comes from configured origins and links rather than component names or types.

Incident summaries show representative paths for manual failures and modeled overload. The path search favors the strongest contribution, then a shorter route. A configured target that loses access can show a nominal route from an origin with offline components marked. Paths are explanations of the model. They do not enumerate every alternative or identify minimal repair sets.

## Redundancy and capacity

Available and Partially available members count as usable. Any requires one member, All requires every member, and Minimum requires K. Below the threshold, the group service is Unavailable. At or above threshold, any impaired member makes it Partial. Fully available members give full coverage. A group is one contributor to the consumer, whose other dependencies still apply.

Active/active uses all usable members after meeting threshold. Active/passive requires a threshold of one and a primary. A usable primary wins. Otherwise the first usable standby in member order is promoted. A recovered primary automatically resumes serving. Promotion and failback are instantaneous.

Each optional capacity profile has one resource, a capacity limit, local demand and warning threshold. Resources include processing, requests, storage and bandwidth. Specify demand and limit in matching units. Group demand is split evenly across active members or assigned to the active/passive winner. Demand is not allocated when the group falls below threshold or the consumer's base service is unavailable. Multiple groups can add load to one member. Members of a group with shared demand must configure the same resource type.

Utilization is 100 × (local demand + allocated demand) ÷ limit. Offline components have no utilization reading. At or above threshold, a component becomes operationally Degraded and contributes Partial service. Capacity cannot directly cause an outage. Partial components remain usable, so allocation does not oscillate between members. The model has no time-dependent queue sizes, latency or real throughput measurements.

## Metrics

| Metric | Formula |
| --- | --- |
| Operational percentage | Online plus Degraded, divided by all modeled components. |
| Service score | Equal-weight average with 1 for Available, 0.5 for Partial and 0 for Unavailable. |
| Full redundancy coverage | Fully available groups divided by all groups. |
| Internal and external coverage | Reachable explicit targets divided by explicit targets for that context when the context has an origin. |
| Important service score | Weighted service score across components with importance greater than one. The number assigned is the weight. |
| Recovery | Manual fault count and remaining modeled impacts. Scenarios also record impaired steps and faults at scenario end. |

A hyphen marks metrics with an empty denominator. Displayed percentages are rounded to whole numbers. These metrics describe a modeled state and do not estimate uptime, latency or SLA compliance.
