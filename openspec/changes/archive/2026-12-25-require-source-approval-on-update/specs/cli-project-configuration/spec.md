# Spec Delta

## ADDED Requirements

### Requirement: Decline trust confirmations by default

The confirmations for granting script trust and for resetting script denial SHALL
default to no. LunaPack SHALL show the default in the prompt and SHALL decline when
the user presses Enter or when the answer cannot be read.

#### Scenario: Press Enter at a trust confirmation

- **WHEN** LunaPack asks to confirm a trust grant or a denial reset and the user
  presses Enter
- **THEN** LunaPack returns a non-success result without changing trust settings

#### Scenario: Read no answer at a trust confirmation

- **WHEN** LunaPack asks for one of these confirmations and cannot read an answer
- **THEN** LunaPack returns a non-success result without changing trust settings
