# F5 Struct requests

Status: done
Plan row: | F5 Struct requests | A public `record struct` request becomes a command, like a class. | S | – | registry test. |

## Goal

An app developer can declare a request as a `record struct` (or `readonly record struct`), and it becomes
a command, appears in help and reaches its handler exactly like a record class.

## Out of scope

- An `ArgumentException` from a struct's constructor becoming a validation error: F6, for classes and
  structs alike.
- Generic structs: excluded, like generic classes.
- Telling record structs from plain structs: any public struct that implements `IRequest<T>` counts, as
  any class does today (design doc 5.1 says "classes or structs").

## Segment and rules

Segment: **params** (`CommandRegistry`, `ArgumentBinder`). cqrs (`Dispatcher`) and app (`RunAsync`'s
handler check) are only verified with tests; no change is expected there.

- params and cqrs never reference each other.
- Bad declarations fail at startup: a struct with more than one public constructor, or a parameter that
  cannot be bound, fails when the commands are built, with the same message as for a class.
- Framework tests do not reference `samples/`; test request types that must not become commands are
  private (see `docs/lessons.md`).

How .NET 8 reflects record structs (checked with a scratch program):

| Declaration | Public constructors |
|---|---|
| `record struct Tick;` | 0 |
| `record struct Tick();` | 1, no parameters |
| `readonly record struct Whisper(string Value);` | 1 |
| a record struct with an extra constructor | 2 |

## Examples

| # | Given | When | Then | Test | Done |
|---|---|---|---|---|---|
| 1 | `readonly record struct WhisperQuery(string Value) : IQuery<string>` | parse `Whisper(x)` | `new WhisperQuery("x")` | `ConsoleCommandsTests.StructRequest_BecomesTheRequest` | [x] |
| 2 | `record struct TickCommand : ICommand` (no parentheses, no constructor) | parse `Tick()` / `Tick(1)` | `default(TickCommand)` / `Parse` error with `Usage: Tick()` | `ConsoleCommandsTests.StructWithoutConstructor_TakesNoArguments` | [x] |
| 3 | the two structs among the test commands | read `All` | they are listed by name with usage `Tick()` and `Whisper(value)` | `ConsoleCommandsTests.All_ListsCommandsByNameWithUsage` (extended) | [x] |
| 4 | a record struct with two public constructors | build the commands | `Command 'Pair': PairCommand needs exactly one public constructor.` | `ConsoleCommandsTests.StructWithTwoConstructors_FailsAtStartup` | [x] |
| 5 | a struct request and its handler | send it with `SendAsync<T>` and with `SendAsync(object)` | both reach the handler and return its value | `DispatcherTests.StructRequest_ReachesItsHandler` | [x] |
| 6 | a public struct command with a handler, in the app | type it at the prompt | the shell receives the struct value | `QuickConsoleAppTests.StructCommand_IsHandedToTheShell` | [x] |
| 7 | a public struct command without a handler | `RunAsync` | stops with `Command 'OrphanStruct' has no handler: add a class implementing ICommandHandler<OrphanStructCommand>.` | `QuickConsoleAppTests.MissingHandler_MessageNamesTheHandlerToWrite` (new case) | [x] |
| 8 | the booking sample | smoke script | output unchanged | by hand | [x] |

### Sample requests as record structs (added at the user's request)

Four new booking commands, all `readonly record struct`s, so the sample shows struct requests in use and
has more to try by hand. They read and change the in-memory `IDataContext`; `Save()` writes it out.

| # | Given | When | Then | Test | Done |
|---|---|---|---|---|---|
| 9 | hotel H1 `HotelCalifornia` with rooms 101, 102 (SGL) and 201, 202 (DBL) | `Hotels()` (struct declared without parentheses) | one summary per hotel: `H1`, `HotelCalifornia`, 4 rooms, types `SGL, DBL` | `BookingHandlersTests.Hotels_ListsEachHotelWithItsRooms` | [x] |
| 10 | the same hotel | `RoomTypes(H1)` / `RoomTypes(ZZ)` | each type with description, room count, amenities and features / `NotFound` | `BookingHandlersTests.RoomTypes_DescribesEachType`, `RoomTypes_UnknownHotel_IsNotFound` | [x] |
| 11 | bookings for H1 (SGL and DBL) and another hotel | `Bookings(H1)` / `Bookings(H1, DBL)` / `Bookings(ZZ)` | H1's bookings by arrival / only DBL / `NotFound` | `BookingHandlersTests.Bookings_ListsTheHotelsBookings_OptionallyByRoomType` (cases), `Bookings_UnknownHotel_IsNotFound` | [x] |
| 12 | the same hotel | `AddRoom(H1, 103, SGL)` | H1 has room 103 of type SGL | `BookingHandlersTests.AddRoom_AddsTheRoom` | [x] |
| 13 | the same hotel | `AddRoom(ZZ, 1, SGL)` / `AddRoom(H1, 103, XXL)` / `AddRoom(H1, 101, SGL)` | `NotFound` / `Validation: Hotel H1 has no room type XXL.` / `Validation: Room 101 already exists in H1.`; nothing added | `BookingHandlersTests.AddRoom_RejectsBadRooms` (cases) | [x] |
| 14 | the booking commands | parse `Hotels()`, `Bookings(H1)`, `Bookings(H1, DBL)`, `AddRoom(H1, 103, SGL)` | the struct requests, `RoomType` null when left out | `CommandBindingTests.StructRequests_Bind` (cases) | [x] |
| 15 | the app with hotel H1 and a booking | type `Hotels()`, `RoomTypes(H1)`, `Bookings(H1)`, `AddRoom(H1, 103, SGL)` | one line per hotel, room type and booking (formats below); `OK` for `AddRoom` | `BookingShellTests.HotelCommands_ShowOneLinePerItem` | [x] |
| 16 | the app | `Help()` | lists `AddRoom()`, `Bookings()`, `Hotels()`, `RoomTypes()` among the commands | `BookingShellTests.Help_ListsCommands_BuiltInsLast` (updated) | [x] |
| 17 | the running sample | `AddRoom(H1, 103, SGL)`, then `Search(H1, 30, SGL)` | free SGL count goes from 2 to 3 | by hand | [x] |

Formats in the shell:

```
H1 HotelCalifornia: 4 rooms (SGL, DBL)
SGL Single Room: 2 rooms; WiFi, TV; Non-smoking
20240901 - 20240903 SGL Prepaid
```

## Approach

1. `QuickConsole/Commands/CommandRegistry.cs`:
   - `IsRequest` accepts value types as well as classes;
   - `CommandDescriptor` keeps `RequestType`, the constructor's `Parameters` and a `Create(values)`
     function instead of the `ConstructorInfo`; a struct with no public constructor has no parameters and
     is created with its default value;
   - more than one public constructor still fails, for structs too.
2. `QuickConsole/Commands/ArgumentBinder.cs`: reads `Parameters` and calls `Create` instead of the
   constructor.
3. `UserInterfaceTest/ConsoleCommandsTests.cs`: private struct request types; examples 1–4.
4. `UserInterfaceTest/DispatcherTests.cs`: private struct request and handler; example 5.
5. `UserInterfaceTest/QuickConsoleAppTests.cs`: public struct command with a handler (6); a public
   handlerless struct added to `Orphans` (7).
6. `QuickConsole.Cqrs/Dispatcher.cs`, `QuickConsole/QuickConsoleApp.cs`: expected unchanged; change only if
   examples 5–7 show a need.
7. Sample: `samples/BookingApp/ConsoleBookingApp/Handlers/Hotels.cs` (new: `HotelsQuery`, `RoomTypesQuery`),
   `Handlers/Bookings.cs` (new: `BookingsQuery`), `Handlers/AddRoom.cs` (new: `AddRoomCommand`), their
   handlers on `IDataContext`; `BookingShell.Describe` shows the new responses.
8. Sample tests: `BookingHandlersTests`, `CommandBindingTests`, `BookingShellTests`.

Deletes: `CommandDescriptor.Constructor`, replaced by `Parameters` and `Create`.

## Docs

- `QuickConsole/README.md`: a request may be a record class or a record struct; "Changed" mentions it.
- Design doc: 5.1 already says "classes or structs"; section 8 moves "struct requests" to Done.
- CQRS doc: check for a statement that requests are classes; change it if there is one.

## Manual check

Smoke script (plan section 8), output unchanged. Then:

```
Hotels()                      -> H1 HotelCalifornia: 5 rooms (SGL, DBL)
RoomTypes(H1)                 -> SGL and DBL lines
Bookings(H1, DBL)             -> DBL bookings only
AddRoom(H1, 103, SGL)         -> OK
Search(H1, 30, SGL)           -> count 3 instead of 2
AddRoom(H1, 103, SGL)         -> Validation: Room 103 already exists in H1.
```

Restart the app afterwards (nothing is saved unless `Save()` is typed; delete `*.json.saved` if it was).

## Notes

- Examples 3–7 passed when first written: examples 1–2 had already made structs commands, and the
  dispatcher and the handler check needed no change. Checked by restoring the classes-only check: all six
  struct tests failed.
- The sample requests (9–17) were added at the user's request after the framework examples were done.
- The real `hotels.json` has 5 rooms in H1 (3 DBL); the test data has 4.
- A booking app left running locked `ConsoleBookingApp/bin`; tests and the smoke run used
  `--artifacts-path` in the scratchpad until it was closed, then the normal build was re-checked.
- Review (low): no findings.
