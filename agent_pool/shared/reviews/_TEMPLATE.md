# Review — $ticket

<!-- Vygeneruj: python -X utf8 agent_pool/scripts/pool.py review-template $ticket > agent_pool/shared/reviews/$ticket.md
     Ticket, agenta a řádky acceptance doplní pool.py ze šablony agent_pool/shared/reviews/_TEMPLATE.md; placeholdery <<…>> přepiš. -->

- **Verdikt:** <<APPROVE | REWORK>> (`<<YYYY-MM-DD>>`, reviewer: `<<reviewer>>`)
- **Větev / worktree:** `agent/$agent/$ticket` (<<worktree, commity, base>>)
- **Outbox:** `<<agent_pool/agents/$agent/outbox/<job>_$ticket.md>>`

## Brány (spustil reviewer ve worktree, TEMP na D:)
- <<příkaz → exit kód, klíčový řádek výstupu>>

## Acceptance
<!-- `pool.py approve $ticket --reviewer … --evidence agent_pool/shared/reviews/$ticket.md` (review = PRVNÍ --evidence) čte tuto sekci.
     Jeden řádek seznamu na kritérium z task_pool.json, ve stejném pořadí; odsazené řádky jsou pokračování.
     Řádek začíná verdiktem, za ním důkaz (příkaz + výsledek nebo cesta):
       PASS — <důkaz>
       FAIL — <co selhalo>                          → approve odmítnut
       NEMĚŘENO VÝJIMKA: <důvod, kdo ji přijal>      (NEMĚŘENO bez VÝJIMKA: → approve odmítnut)
       VÝJIMKA: <důvod, kdo ji přijal> — <náhradní důkaz>
     Odmítnut je i jiný počet řádků, jiné číslo řádku než pořadí a nevyplněný placeholder <<…>>. PD-009: výsledkový test spouští reviewer sám. -->
$acceptance_rows

## Nálezy → follow-ups
- <<nález → follow-up / rework, nebo „žádné“>>
