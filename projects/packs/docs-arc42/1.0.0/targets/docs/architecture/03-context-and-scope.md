# 3. Context and Scope

This section draws the border of the system: who uses it, which other systems
it talks to, and what is deliberately outside. It answers the question of what
the team is responsible for.

## Business Context

The diagram shows the system as one box, with its users and the neighboring
systems around it. This is the system context level of the C4 model. Replace
the example names and keep one line for each kind of user and each
neighboring system.

```mermaid
flowchart TB
    user["Example user<br/>[Person]<br/>Says what this person wants from the system"]
    system["Example system<br/>[Software system]<br/>Says what the system does"]
    neighbor["Example neighboring system<br/>[Software system]<br/>Says what it provides or receives"]

    user -->|"Uses"| system
    system -->|"Reads data from"| neighbor
```

| Neighbor                   | What is exchanged, and in which direction |
| -------------------------- | ----------------------------------------- |
| Example user               | Replace this row.                         |
| Example neighboring system | Replace this row.                         |

## Technical Context

Name the channel for each line in the diagram: the protocol, the data format,
and who starts the exchange.

| Connection                     | Protocol and format | Started by |
| ------------------------------ | ------------------- | ---------- |
| System to the example neighbor | Replace this row.   | System     |
