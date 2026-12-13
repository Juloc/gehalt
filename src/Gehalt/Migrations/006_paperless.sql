-- Milestone 2, slice 2b: one read-only Paperless connection per person (ARCHITECTURE 5). The token is sealed with the base's SecretBox, bound to this row
-- (table, column and user id), and never leaves the server. Every row names its person (DATA-03) and goes with the person (AUTH-12).
create table paperless_connections (
  user_id       uuid primary key references users (id) on delete cascade,
  base_url      text not null,
  token_sealed  bytea not null,
  -- {payslipTypes, contractTypes, text}: two patterns that Gehalt matches against the names of the document types (Paperless filters names only by contains or exact), and an optional text
  query         jsonb not null,
  -- the cursor of the search: the id of the newest find that was handled with nothing failed before it
  last_seen_id  bigint not null default 0,
  last_run_at   timestamptz,
  -- a code only (never a message that could hold an address or a token)
  last_error    text,
  created_at    timestamptz not null
);
