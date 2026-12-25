# 5. Building Block View

This section shows the parts that the system is made of and what each part is
responsible for. Start with the top level and add detail only for the parts
that are hard to understand.

## Level 1: Containers

The diagram opens the system box from
[Context and Scope](03-context-and-scope.md). It shows the units that are
deployed and run on their own, such as an application, a service, or a
database. This is the container level of the C4 model. Replace the example
names, and write the technology of each unit in the square brackets.

```mermaid
flowchart TB
    user["Example user<br/>[Person]"]
    neighbor["Example neighboring system<br/>[Software system]"]

    subgraph system["Example system"]
        application["Example application<br/>[Container: technology]<br/>Says what it is responsible for"]
        service["Example service<br/>[Container: technology]<br/>Says what it is responsible for"]
        database[("Example database<br/>[Container: technology]<br/>Says what it stores")]
    end

    user -->|"Uses"| application
    application -->|"Calls"| service
    service -->|"Reads and writes"| database
    service -->|"Reads data from"| neighbor
```

| Container           | Responsibility    | Source folder     |
| ------------------- | ----------------- | ----------------- |
| Example application | Replace this row. | Replace this row. |
| Example service     | Replace this row. | Replace this row. |
| Example database    | Replace this row. | Replace this row. |

## Level 2: Components

Add one subsection for each container whose inner structure a new developer
has to know. Describe its components and how they depend on each other. Do not
draw what the code already shows clearly.
