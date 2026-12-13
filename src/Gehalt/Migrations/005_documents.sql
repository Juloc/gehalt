-- Milestone 2: documents, payslips, contract states (ARCHITECTURE 2.2). Every row names its person (DATA-03) and goes with the person (AUTH-12).

-- one file of the base's file part as a thing to read and commit; a dismissed row stays, so the same document is not found again
create table documents (
  id            uuid primary key,
  user_id       uuid not null references users (id) on delete cascade,
  file_id       uuid not null references files (id) on delete cascade,
  sha256        bytea not null,
  kind          text not null check (kind in ('payslip', 'contract', 'pension_statement', 'other')),
  source        text not null check (source in ('upload', 'paperless')),
  paperless_id  bigint,
  status        text not null default 'pending' check (status in ('pending', 'reading', 'needs_review', 'committed', 'dismissed', 'failed')),
  attempts      smallint not null default 0,
  error_code    text,
  draft         jsonb,
  reader        text check (reader in ('parser', 'ai', 'manual')),
  confidence    numeric(3, 2) check (confidence between 0 and 1),
  created_at    timestamptz not null default now(),
  committed_at  timestamptz,
  unique (user_id, sha256),
  unique (user_id, paperless_id)
);
create index documents_status_idx on documents (status, created_at);
create index documents_user_idx on documents (user_id, created_at desc);

-- one confirmed payslip per month (FullWorth let a second one for the same month in); the period is the first of the month
create table payslips (
  id                    uuid primary key,
  user_id               uuid not null references users (id) on delete cascade,
  period                date not null check (extract(day from period) = 1),
  gross                 numeric(14, 2) not null check (gross >= 0),
  net                   numeric(14, 2) not null check (net >= 0),
  payout                numeric(14, 2) not null check (payout >= 0),
  wage_tax              numeric(14, 2) not null default 0,
  solidarity            numeric(14, 2) not null default 0,
  church_tax            numeric(14, 2) not null default 0,
  pension_ins           numeric(14, 2) not null default 0,
  unemployment_ins      numeric(14, 2) not null default 0,
  health_ins            numeric(14, 2) not null default 0,
  care_ins              numeric(14, 2) not null default 0,
  company_car_benefit   numeric(14, 2) not null default 0,
  bav_employee          numeric(14, 2) not null default 0,
  bav_employer          numeric(14, 2) not null default 0,
  bonus                 numeric(14, 2) not null default 0,
  note                  text,
  document_id           uuid references documents (id) on delete set null,
  created_at            timestamptz not null default now(),
  updated_at            timestamptz not null default now(),
  unique (user_id, period)
);

-- a confirmed state of the contract; the change log and the check against the payslips are computed, not stored
create table contract_states (
  id                  uuid primary key,
  user_id             uuid not null references users (id) on delete cascade,
  valid_from          date not null,
  kind                text not null check (kind in ('contract', 'addendum')),
  gross_monthly       numeric(14, 2) not null check (gross_monthly >= 0),
  employer            text,
  weekly_hours        numeric(5, 2),
  vacation_days       numeric(5, 2),
  company_car         boolean not null default false,
  bav_employer_share  numeric(14, 2),
  notice_period       text,
  position            text,
  extras              jsonb not null default '[]',
  note                text,
  document_id         uuid references documents (id) on delete set null,
  created_at          timestamptz not null default now(),
  updated_at          timestamptz not null default now(),
  unique (user_id, valid_from, kind)
);
