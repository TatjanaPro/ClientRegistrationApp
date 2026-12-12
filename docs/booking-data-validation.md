# Booking datu garumi un validācija

Booking daļā teksta lauku garumi ir ierobežoti ar `MaxLength`, bet skaitliskajiem laukiem izmantots `Range` vai EF Core precizitātes iestatījums.

| Lauks | C# tips | MySQL tips / garums | Validācija |
|---|---|---|---|
| `Id` | `int` | `int` | EF Core primārā atslēga |
| `BookingNumber` | `string` | `varchar(50)` | `[Required]`, `[MaxLength(50)]`; unikāls indekss |
| `UserId` | `string` | `varchar(255)` | `[Required]`, `[MaxLength(255)]`; garums saskaņots ar ASP.NET Identity lietotāja ID |
| `TravelId` | `int` | `int` | `[Range(1, int.MaxValue)]` pieprasījumā |
| `PersonCount` | `int` | `int` | `[Range(1, 100)]` modelī un pieprasījumos |
| `TotalPrice` | `decimal` | `decimal(10,2)` | EF Core `HasPrecision(10, 2)` |
| `Status` | `BookingStatus` (`enum`) | `int` | Atļautās vērtības definē `BookingStatus` |
| `CreatedAt` | `DateTime` | `datetime(6)` | Automātiski iestata izveides brīdī |

## Piezīmes

- `MaxLength` ir paredzēts teksta laukiem (`string`), nevis `int`, `decimal`, `DateTime` vai `enum` laukiem.
- `BookingNumber` garums jau bija ierobežots līdz 50 simboliem; tas ir saglabāts.
- `UserId` ierobežots līdz 255 simboliem, lai atbilstu ASP.NET Identity noklusētajam string lietotāja ID kolonnas garumam šajā projektā.
- `CreateBookingRequest` validē `TravelId` un `PersonCount`. Tā kā kontrolieris izmanto `[ApiController]`, nederīgs pieprasījums tiek noraidīts ar HTTP 400.
- `TotalPrice` jau ir konfigurēts ar `HasPrecision(10, 2)` failā `Data/ApplicationDbContext.cs`.
