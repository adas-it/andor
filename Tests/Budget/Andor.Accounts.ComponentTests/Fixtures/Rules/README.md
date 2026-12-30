# Bills and payslips for the document rules

Used to test the reading by the AI together with the rules of an account. This repository is public:

- `galp-*`, `indaqua-*` and `meo-*` are real bills turned into images, with the personal data painted over (name, address, tax
  number, IBAN, direct debit authorization, customer, contract, service, phone and meter numbers, barcodes and QR codes)
  and made-up invoice numbers. There is no text under the boxes and no metadata of the original.
- `holerite-*` are made up: company, person and amounts.

Never add an original here; originals belong in `Fixtures/Private/`, which is git-ignored.

What each document says is written in `DocumentRuleSamples.cs`.
