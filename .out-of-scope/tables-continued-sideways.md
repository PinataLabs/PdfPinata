# Tables continued on pages to the side

PinataLayout does not continue a table that is wider than the page on further pages. The columns past
the page edge are cut off, whatever `PageSetup.HorizontalPageBreak` says.

## Why this is out of scope

PinataLayout lays a document out from top to bottom. A page break is a place in that one direction,
and headers, footers, page numbers and what follows a table all rest on it. Continuing a table to the
side adds a second direction, and each of these then needs a rule of its own:

- the order of the pages, when a table is both too wide and too long
- which columns repeat, and what happens when they leave no room for another
- cells merged across the break, and a single column wider than a page
- the page the next paragraph starts on
- headers, footers and page numbers on the further pages
- the structure tree of tagged output, where the pieces have to stay one table
- tables in headers, footers, text frames and cells, which have no further page

That is a large addition to the layout engine for something no user is known to have asked for. The
three properties that describe it, `PageSetup.HorizontalPageBreak`, `Column.HeadingFormat` and
`Column.KeepWith`, exist because MDDDL reads and writes them. They have no effect on layout.

A wide table can be given a landscape section, narrower columns or a smaller font, or be split into
several tables by the caller, who knows which columns belong together.

A user with a real need for it would be a reason to look at this again.

## Prior requests

- #628: "Continue a table wider than the page on further pages when HorizontalPageBreak is set"
