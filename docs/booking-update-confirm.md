# Booking rediģēšana un apstiprināšana

Šajā papildinājumā ir ieviestas divas Booking funkcijas. `Traveller` funkcionalitāte nav mainīta.

## 1. Rezervācijas rediģēšana

**HTTP:** `PUT /api/bookings/{id}`

**Autorizācija:** nepieciešams autentificēts lietotājs. Lietotājs var rediģēt tikai savu rezervāciju.

**Atļautais statuss:** `Pending`.

Pieprasījuma piemērs:

```json
{
  "personCount": 3
}
```

Sistēma:
- pārbauda, vai personu skaits ir no 1 līdz 100;
- pārbauda, vai rezervācija pieder pašreizējam lietotājam;
- atļauj rediģēt tikai `Pending` rezervāciju;
- pārbauda, vai ceļojums joprojām ir aktīvs;
- atkārtoti pārbauda pieejamo vietu skaitu, neieskaitot pašu rediģējamo rezervāciju;
- pārrēķina `TotalPrice` pēc ceļojuma cenas vienai personai;
- saglabā izmaiņas transakcijā ar `Serializable` izolācijas līmeni.

Veiksmīgas atbildes piemērs: HTTP `200 OK` ar atjauninātajiem rezervācijas datiem.

Iespējamās kļūdas:
- `400 Bad Request` — nederīgs personu skaits;
- `401 Unauthorized` — lietotājs nav autentificēts;
- `404 Not Found` — rezervācija nav atrasta vai nepieder lietotājam;
- `409 Conflict` — rezervācija nav `Pending`, ceļojums nav aktīvs vai nepietiek vietu.

## 2. Rezervācijas apstiprināšana

**HTTP:** `PUT /api/bookings/{id}/confirm`

**Autorizācija:** tikai lietotājs ar `Admin` lomu.

**Atļautais statuss:** `Pending`.

Pieprasījuma body nav nepieciešams.

Sistēma:
- atrod rezervāciju;
- pārbauda, ka tās statuss ir `Pending`;
- pārbauda, ka ceļojums ir aktīvs;
- maina statusu uz `Confirmed`;
- saglabā izmaiņas datubāzē transakcijā.

Veiksmīgas atbildes piemērs: HTTP `200 OK` ar statusu `Confirmed`.

Iespējamās kļūdas:
- `401 Unauthorized` — lietotājs nav autentificēts;
- `403 Forbidden` — lietotājam nav `Admin` lomas;
- `404 Not Found` — rezervācija nav atrasta;
- `409 Conflict` — rezervācija nav `Pending` vai ceļojums nav aktīvs.

## 3. Pārbaude ar Postman

1. Autentificējies kā klients un izveido rezervāciju. Saglabā tās `id`.
2. Izsauc `PUT /api/bookings/{id}` ar JSON body `{"personCount": 3}`. Pārbaudi, vai mainās `PersonCount` un `TotalPrice`.
3. Mēģini rediģēt rezervāciju ar personu skaitu `0` vai `101`; sagaidāms `400`.
4. Mēģini rediģēt cita lietotāja rezervāciju; sagaidāms `404`.
5. Autentificējies kā lietotājs ar `Admin` lomu un izsauc `PUT /api/bookings/{id}/confirm`. Sagaidāmais statuss ir `Confirmed`.
6. Izsauc apstiprināšanas endpoint atkārtoti; sagaidāms `409`.
7. Izsauc apstiprināšanas endpoint kā parasts klients; sagaidāms `403`.

Piezīme: projektā tiek izveidotas `Admin` un `Client` lomas, bet administratora lietotājam pašam jābūt piešķirtai `Admin` lomai. Lomas eksistence automātiski nepiešķir šo lomu konkrētam lietotājam.
