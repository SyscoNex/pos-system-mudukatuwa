ALTER TABLE tenant_memberships
  DROP CHECK ck_memberships_role,
  ADD CONSTRAINT ck_memberships_role_v2 CHECK (role IN ('ADMINISTRATOR','STAFF','CASHIER'));
