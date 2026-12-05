# Converge IFC

## Instalarea

Este o extensie pentru aplicația desktop Lapin, 0.1.2485 sau mai nouă: **Fișier → Extensii…**, caută **Converge IFC**, **Instalează**, apoi repornește Lapin.

## Ce este

**Converge IFC** este un server pentru livrabile IFC, un mediu comun de date după ISO 19650: fișiere cu versiuni și coduri de revizie, care trec din lucru în partajat și publicat, cu probleme (BCF). **Fișier → Colaborare → Converge IFC: Trimite…** și **Converge IFC: Preia…** schimbă fișiere IFC cu el din Lapin.

Sunt în aplicația desktop, nu în Lapin pentru browser. Folosește-le când livrabilele echipei stau pe un asemenea server; ca proiectul Lapin însuși să stea pe un server, cu istoricul lui, folosește **Salvează pe server…**. Într-o sesiune partajată le poate folosi doar gazda: contul este al ei.

Ai nevoie de un cont pe un server Converge IFC (next.converge.ing sau serverul firmei tale) și de un rol în proiect: orice membru poate prelua fișiere; ca să trimiți, îți trebuie rolul de autor, verificator sau aprobator.

## Conectarea

Prima dată, oricare dintre dialoguri îți cere contul:

- **Server**: serverul Converge IFC, `https://next.converge.ing` (butonul **Folosește serverul Converge IFC** îl completează), sau adresa serverului firmei tale, de exemplu `https://cde.example.com`. Trebuie să fie `https` (`http` doar pentru un server de pe acest calculator).
- **Token**: un token personal de API pe care îl creezi pe server, în meniul contului, la **API tokens**. **Creează un token** deschide pagina aceea în browser.
- **Ține minte**: tokenul stă în spațiul securizat al calculatorului (Keychain, Credential Manager sau Secret Service). Nu e scris niciodată în proiect, în setările Lapin sau într-un raport.

Nu ai încă un cont? **Înregistrează-te** deschide pagina de înregistrare a serverului în browser. Ambele linkuri duc la serverul din câmpul Server sau, cât timp câmpul e gol, la serverul Converge IFC.

**Conectare** verifică tokenul la server. Apoi dialogurile arată numele tău și serverul; **Deconectare** uită contul și tokenul lui de pe acest calculator.

## Trimiterea

1. Alege **Fișier → Colaborare → Converge IFC: Trimite…**.
2. Alege **Proiectul** sau fă unul cu **Proiect nou**: un **Cod** de 2–8 litere sau cifre (propus din numele proiectului Lapin), un **Nume** și, când poți face proiecte în mai multe, **Spațiul de lucru**; apoi **Creează**. Butonul apare doar când contul tău poate face proiecte: un administrator al serverului sau administratorul unui spațiu de lucru. Devii managerul informațiilor și autor al noului proiect, deci poți trimite în el imediat.
3. La **Trimite ca**, alege **Fișier nou** și dă-i **Numele**, sau **Versiune nouă** și alege **Fișierul**: unul dintre fișierele `.ifc` ale proiectului. Lapin pornește de la fișierul în care ai trimis ultima dată (sau unul cu numele proiectului); altfel de la **Fișier nou**. La **Versiune nouă** dialogul arată imaginea fișierului, ca la **Preia…**. Un fișier primește o versiune nouă doar cât este **în lucru**: pentru unul partajat, publicat sau arhivat, începe întâi pe server o revizie nouă.
4. Alege **Schema**: IFC4, citit peste tot, sau IFC4X3, pentru teren și infrastructură.
5. **Trimite** scrie tot proiectul într-un singur fișier IFC și îl încarcă; **Renunță** oprește.

Dialogul spune apoi revizia fișierului de pe server, de exemplu `P01.2`. Versiunea nouă e în lucru acolo: partajarea, verificarea și publicarea se fac pe server.

Fiecare export poartă ora la care a fost făcut, deci o nouă trimitere face mereu o versiune nouă, chiar dacă modelul nu s-a schimbat.

## Planșe împreună cu modelul

La **Planșe**, Trimite arată planurile de etaj și secțiunile proiectului. Fiecare bifată pleacă împreună cu modelul ca DXF, cu cote, etichete și texte, numită după model și vedere (`Casa_Parter.dxf`). O planșă trimisă înainte primește o versiune nouă a aceluiași fișier. Pe server, fiecare planșă devine o planșă a modelului tocmai trimis și este așezată în el:

- un plan de etaj stă la cota etajului său, rotit cum e rotit planul în Lapin;
- o secțiune stă pe linia ei de tăiere, astfel încât Converge poate arăta tăietura în model.

O secțiune în trepte, sau una care nu e verticală, este trimisă, dar nu este așezată. Lista de după trimitere spune care planșe au fost așezate. Un server care încă nu poate așeza secțiuni le primește ca planșe obișnuite.

## Preluarea

1. Alege **Fișier → Colaborare → Converge IFC: Preia…**.
2. Alege **Proiectul**, **Fișierul** (`.ifc` sau `.ifczip`) și **Versiunea** (implicit cea curentă, marcată ●). Dialogul arată imaginea modelului când serverul are una (mișcă mouse-ul peste ea ca să rotești modelul): se face când cineva deschide modelul în vizualizatorul 3D al serverului și arată cea mai nouă versiune care are imagine.
3. **Preia…**: Lapin îl descarcă în dosarul lui pentru acel fișier (`%LOCALAPPDATA%\lapin-converge\files`, câte un dosar pentru fiecare fișier de pe server, același pentru toate versiunile), verifică suma de control a serverului și deschide dialogul **Import IFC**, unde alegi ce intră și cum: recunoscut ca elemente Lapin, ca referințe sau **legat**.

Un fișier arhivat se salvează dezarhivat. O descărcare deteriorată, sau mai mare decât a spus serverul că este fișierul, e refuzată: nu se păstrează nimic din ea, iar un fișier aflat deja în acel loc rămâne cum era.

## Subiecte BCF

**File → Collaborate → Converge IFC: BCF topics…** aduce împreună subiectele BCF ale proiectului și subiectele unui proiect de pe server. În Lapin, ele sunt la **Manage → Model remarks**. Alege proiectul, apoi:

- **Sincronizează** trimite subiectele acestui proiect pe server, apoi aduce aici subiectele serverului. Un subiect nou pe oricare parte devine un subiect nou pe cealaltă. Fiecare subiect, comentariu și punct de vedere păstrează același GUID pe ambele părți, astfel încât următoarea sincronizare îl găsește din nou.
- **Doar preia** aduce aici subiectele serverului fără să trimită nimic. Folosește-o când rolul tău în proiect îți permite doar să citești subiectele.

Când un subiect a fost modificat pe ambele părți, câștigă modificarea mai recentă. Comentariile și punctele de vedere se adaugă pe ambele părți, cu elementele pe care le selectează și cu imaginile lor. Un comentariu editat aici înlocuiește textul de pe server când editarea ta e mai recentă. Nimic nu se șterge pe nicio parte: șterge singur un subiect pe ambele părți. Aducerea subiectelor aici se poate anula într-un singur pas.

**Starea subiectului.** BCF lasă stările, tipurile de subiect și prioritățile la alegerea fiecărui proiect. Converge IFC propune stările buildingSMART: Open, In Progress, Closed și ReOpened. O valoare care diferă doar prin majuscule este scrisă cum o scrie cealaltă parte: „In progress” din Lapin ajunge „In Progress” și se întoarce „In progress”. „Resolved” din Lapin nu este una dintre stările buildingSMART: este trimisă așa cum este, iar Converge IFC o arată după celelalte.

## Un model legat ținut la zi

Ca să urmărești modelul unui consultant, adu-l **legat**. Mai târziu, preia versiunea mai nouă: ajunge în același loc ca înainte. Lapin vede că proiectul leagă fișierul și întreabă înainte să descarce ceva: *Proiectul leagă acest fișier ca „Hall”. Îl înlocuiești cu versiunea pe care o aduci și recitești legătura?*

- **OK**: fișierul este înlocuit și legătura citită din nou, într-un singur pas. **Anulează** aduce modelul cum era; fișierul de pe calculator rămâne cel nou. Ca să-l ai iar pe cel vechi, preia din nou versiunea lui.
- **Renunță**: nu se descarcă și nu se schimbă nimic.

## Când ceva nu merge

Mesajele serverului și ale motorului apar în engleză.

| Ce spune Lapin | Ce faci |
|---|---|
| *the server did not accept the token* | verifică tokenul sau creează altul pe server |
| *the server could not be reached* | verifică adresa și conexiunea |
| *it is not there* | verifică adresa și că ești membru al proiectului |
| *the account may not do that here*, sau rolurile tale nu permit trimiterea | cere administratorului proiectului rolul de autor |
| *the file is larger than the server takes* | întreabă administratorul serverului despre limita de mărime |
| *the file arrived damaged* sau *the server sent more than the file's size* | încearcă din nou; dacă se repetă, anunță administratorul serverului |
| *Use https* | scrie adresa cu `https://` |
| tokenul nu a putut fi păstrat pe acest calculator | ești conectat până închizi Lapin; data viitoare te conectezi din nou |
