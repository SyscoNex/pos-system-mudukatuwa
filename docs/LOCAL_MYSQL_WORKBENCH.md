# Local MySQL Workbench

From the repository root in PowerShell, start the existing MySQL container:

```powershell
.\scripts\Local-Conex360.ps1 -DatabaseOnly
```

Omit `-DatabaseOnly` to start the frontend and API as well. Both commands use the `conex360` Docker project and the existing data volume.

| Workbench setting | Value |
| --- | --- |
| Connection method | Standard TCP/IP |
| Hostname | `127.0.0.1` |
| Port | `3307` |
| Username | `conex_workbench` |
| Default schema | `conex360_auth_review` |
| SSL | Require |

Copy the inspection password from the local secret file without displaying it:

```powershell
Get-Content .local/auth-review/mysql-workbench-password -Raw | Set-Clipboard
```

Paste it into Workbench's password prompt or vault. Expand **Schemas → conex360_auth_review → Tables**. Right-click a table and choose **Select Rows** to inspect its records. The account has read-only access to the Conex360 schema.

If the mapping or account needs repair, start the existing local database and run `.\scripts\Enable-WorkbenchAccess.ps1`. This may briefly restart MySQL. Low-level Compose commands for this local stack must include both `infrastructure/compose.auth-review.yaml` and `infrastructure/compose.workbench.yaml` to attach the existing volumes and publish the Workbench port. SchoolGrid uses a separate Docker project on port 3306.
