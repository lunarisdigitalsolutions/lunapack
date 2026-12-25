# 6. Runtime View

This section shows how the building blocks work together at run time. Pick the
few flows that matter: the most important use case, a flow that crosses
several parts, and what happens when something fails.

## Example flow

Replace the example with a real flow, and add one subsection for each further
flow.

```mermaid
sequenceDiagram
    actor user as Example user
    participant application as Example application
    participant service as Example service

    user->>application: Starts an action
    application->>service: Sends a request
    service-->>application: Returns the result
    application-->>user: Shows the result
```

Say below the diagram what the picture cannot show: timeouts, retries, and
what the user sees when a step fails.
