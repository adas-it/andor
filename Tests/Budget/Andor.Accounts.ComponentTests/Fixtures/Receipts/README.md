# Receipt photos

Real receipts used to test the reading by the AI. This repository is public: **the personal data was painted over in black**
(tax number of the buyer, QR codes and barcodes, payment authorization codes, customer, loyalty and coupon numbers, names
of employees) and the files have no metadata. Never add an original here; originals belong in `Fixtures/Private/`, which is
git-ignored. The fiscal QR code of a Portuguese receipt holds the tax number of the buyer, so cover it too.

Left visible on purpose: the last 4 digits of the card (they link the payment method) and the amounts of the loyalty card
in the Galp and Continente receipts (store balance).

What each photo says is written in `ReceiptSamples.cs`.
