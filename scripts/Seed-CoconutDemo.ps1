param([switch]$CheckOnly, [switch]$ChooseNewPassword, [PSCredential]$Credential, [SecureString]$ReplacementPassword)

$ErrorActionPreference = 'Stop'
$base = 'http://127.0.0.1:3602/api/v1'
$reason = 'Coconut Demo training dataset'
$session = New-Object Microsoft.PowerShell.Commands.WebRequestSession
$context = $null
$authenticated = $false
$checkpoint = Join-Path (Split-Path $PSScriptRoot -Parent) 'artifacts/auth-review/coconut-demo-seed.json'
$steps = @{}
if (Test-Path -LiteralPath $checkpoint) {
    $saved = Get-Content -LiteralPath $checkpoint -Raw | ConvertFrom-Json
    if ($saved) { foreach ($p in $saved.PSObject.Properties) { $steps[$p.Name] = $p.Value } }
}

function Call-Api($path, $method = 'GET', $data = $null) {
    $headers = @{}
    if ($context) { $headers['X-Conex360-Context'] = [string]$context }
    $params = @{ Uri = $base + $path; Method = $method; WebSession = $session; Headers = $headers; TimeoutSec = 30 }
    if ($method -ne 'GET') {
        $headers['X-CSRF-TOKEN'] = (Invoke-RestMethod -Uri "$base/auth/csrf" -WebSession $session -TimeoutSec 15).token
        if ($null -ne $data) {
            $params.ContentType = 'application/json'
            $params.Body = ConvertTo-Json -InputObject $data -Depth 20 -Compress
        }
    }
    try { return (Invoke-RestMethod @params) }
    catch {
        $detail = $null
        try { $detail = $_.ErrorDetails.Message | ConvertFrom-Json } catch {}
        throw "$method ${path}: $($_.Exception.Message) $($detail.code) $($detail.title)"
    }
}

function Operation-Id([string]$key) {
    $hash = [Security.Cryptography.SHA256]::Create()
    try {
        $bytes = $hash.ComputeHash([Text.Encoding]::UTF8.GetBytes("conex360:coconut-demo:22:v1:$key"))
        [guid]::new([byte[]]$bytes[0..15]).ToString()
    } finally { $hash.Dispose() }
}

function Save-Step($key, $path, $body, $method = 'POST') {
    if ($steps.ContainsKey($key)) { return $steps[$key] }
    if ($body.ContainsKey('operationId')) { $body.operationId = Operation-Id $key }
    $result = Call-Api $path $method $body
    $steps[$key] = $result
    $parent = Split-Path $checkpoint -Parent
    [void](New-Item -ItemType Directory -Force -Path $parent)
    $tmp = "$checkpoint.tmp"
    [IO.File]::WriteAllText($tmp, (ConvertTo-Json -InputObject $steps -Depth 25))
    Move-Item -LiteralPath $tmp -Destination $checkpoint -Force
    Write-Host "Done: $key"
    $result
}

function Item-Line($item, $qty, $cost, $lot = $null, $expiry = $null, $condition = 'AVAILABLE') {
    @{
        itemId = $item.product.id; itemVersion = $item.product.version
        itemUnitId = $item.units[0].id; unitVersion = $item.units[0].version
        quantity = $qty; enteredUnitCost = $cost; condition = $condition
        lotCode = $lot; expiresOn = $expiry
    }
}

function Stock-Row($warehouse, $item, $condition, $lot) {
    $rows = Call-Api "/inventory/stock?warehouseId=$($warehouse.id)&itemId=$($item.product.id)&batch=$lot"
    $match = @($rows | Where-Object condition -eq $condition)
    if ($match.Count -ne 1) { throw "Expected one $condition stock bucket for $lot." }
    $match[0]
}

function Add-Sale($key, $warehouse, $item, $quantity, $customer, $cash, $card = $null, $discount = $null) {
    if ($steps.ContainsKey($key)) { return $steps[$key] }
    $cart = @{
        warehouseId = $warehouse.id; customerId = $customer
        lines = @(@{ itemId = $item.product.id; itemUnitId = $item.units[0].id; quantity = $quantity })
    }
    if ($discount) { $cart.discount = @{kind = 'FIXED'; value = $discount}; $cart.discountReason = $reason }
    $quote = Call-Api '/pos/quote' 'POST' $cart
    $payments = @()
    if ($cash) { $payments += @{method = 'CASH'; amount = $cash; tender = $cash} }
    if ($card) { $payments += @{method = 'CARD_MANUAL'; amount = $card} }
    Save-Step $key '/pos/sales' @{operationId = ''; cart = $cart; quoteId = $quote.quoteId; confirmedTotal = $quote.total; payments = $payments}
}

if (!$credential) { $credential = Get-Credential -UserName 'admin@example.invalid' -Message 'Sign in to Coconut Demo on the local Conex360 review app' }
if (!$credential) { throw 'No credentials entered.' }
try {
    try {
        $signIn = Call-Api '/auth/login' 'POST' @{email = $credential.UserName; password = $credential.GetNetworkCredential().Password}
        $authenticated = $true
        $membership = @($signIn.memberships | Where-Object { $_.businessName -ceq 'Coconut Demo' -and $_.role -ceq 'ADMINISTRATOR' })
        if ($membership.Count -ne 1) { throw 'This login must have one Administrator membership named Coconut Demo.' }
        if ($ChooseNewPassword) {
            if (!$signIn.user.mustChangePassword) { throw 'This temporary password has already been replaced.' }
            Write-Host 'Choose a new Coconut Demo Administrator password (15 characters or more).'
            $ReplacementPassword = Read-Host 'New password' -AsSecureString
            $confirmation = Read-Host 'Confirm new password' -AsSecureString
            if ([Net.NetworkCredential]::new('', $ReplacementPassword).Password -cne [Net.NetworkCredential]::new('', $confirmation).Password) {
                throw 'Passwords did not match. Use the temporary password in the web app to try again.'
            }
        }
        if ($signIn.user.mustChangePassword -and $ReplacementPassword) {
            $next = [Net.NetworkCredential]::new('', $ReplacementPassword)
            try {
                $signIn = Call-Api '/auth/password' 'POST' @{currentPassword = $credential.GetNetworkCredential().Password; newPassword = $next.Password}
            } finally { $next = $null }
        }
    } finally { $credential = $null }
    if ($signIn.user.mustChangePassword) { throw 'Complete the required password change in the app before seeding.' }
    if ($ChooseNewPassword) { Write-Host 'Password changed. Sign in to Coconut Demo with your new password.'; return }
    $signedIn = Call-Api '/auth/context' 'POST' @{membershipId = $membership[0].id; expectedContextVersion = $signIn.contextVersion}
    $context = $signedIn.contextVersion
    $profile = Call-Api '/business/'
    if ("$($profile.id)" -ne '22' -or "$($profile.tenantId)" -ne '22' -or $profile.businessName -cne 'Coconut Demo') {
        throw 'Expected local Coconut Demo tenant 22 and company 22.'
    }
    if ($CheckOnly) { Write-Host 'Authenticated Coconut Demo Administrator confirmed.'; return }
    if ((Call-Api '/organization/context').selectedBranchId) {
        $selected = Call-Api '/organization/context' 'POST' @{branchId = $null}
        $context = $selected.contextVersion
    }
    $currency = $profile.currencyCode
    $clock = [TimeZoneInfo]::FindSystemTimeZoneById($profile.timezone)
    $today = [TimeZoneInfo]::ConvertTime([DateTimeOffset]::UtcNow, $clock).Date
    $day = $today.ToString('yyyy-MM-dd')
    $shortExpiry = $today.AddDays(12).ToString('yyyy-MM-dd')
    $longExpiry = $today.AddDays(110).ToString('yyyy-MM-dd')
    $factory = Save-Step 'factory' '/organization/outlets' @{code = 'DEMO-FACTORY'; name = 'Demo Factory'; isActive = $true; expectedVersion = '0'; reason = $reason}
    $store = Save-Step 'shop' '/organization/outlets' @{code = 'DEMO-SHOP'; name = 'Demo Retail Shop'; isActive = $true; expectedVersion = '0'; reason = $reason}
    $depot = Save-Step 'depot' '/organization/outlets' @{code = 'DEMO-DEPOT'; name = 'Demo Distribution Depot'; isActive = $true; expectedVersion = '0'; reason = $reason}
    $source = @(Call-Api "/organization/warehouses?branchId=$($factory.id)")[0]
    $retail = @(Call-Api "/organization/warehouses?branchId=$($store.id)")[0]
    $distribution = @(Call-Api "/organization/warehouses?branchId=$($depot.id)")[0]
    $null = Save-Step 'archive warehouse' '/organization/warehouses' @{branchId = $depot.id; code = 'DEMO-ARCHIVE'; name = 'Demo Archive Warehouse'; isActive = $false; isDefault = $false; expectedVersion = '0'; reason = $reason}
    $null = Save-Step 'standard units' '/catalog/units/defaults' @{}
    $units = @(Call-Api '/catalog/units')
    $each = ($units | Where-Object code -eq 'EA').id
    $kg = ($units | Where-Object code -eq 'KG').id
    $carton = ($units | Where-Object code -eq 'CARTON').id
    if (!$each -or !$kg -or !$carton) { throw 'Expected EA, KG and CARTON from the standard unit list.' }
    $rawCategory = Save-Step 'ingredients category' '/catalog/categories' @{code = 'DEMO-ING'; name = 'Demo Ingredients'; isActive = $true; expectedVersion = '0'; reason = $reason}
    $packCategory = Save-Step 'packaging category' '/catalog/categories' @{code = 'DEMO-PACK'; name = 'Demo Packaging'; isActive = $true; expectedVersion = '0'; reason = $reason}
    $finishedCategory = Save-Step 'retail category' '/catalog/categories' @{code = 'DEMO-RETAIL'; name = 'Demo Retail Products'; isActive = $true; expectedVersion = '0'; reason = $reason}
    $supplier = Save-Step 'coconut supplier' '/catalog/suppliers' @{code = 'DEMO-GROWER'; name = 'Demo Coconut Growers'; email = 'growers@example.invalid'; isActive = $true; expectedVersion = '0'; reason = $reason}
    $null = Save-Step 'packaging supplier' '/catalog/suppliers' @{code = 'DEMO-BOTTLES'; name = 'Demo Packaging Company'; email = 'packaging@example.invalid'; isActive = $true; expectedVersion = '0'; reason = $reason}
    $retailCustomer = Save-Step 'retail customer' '/pos/customers' @{code = 'DEMO-RETAIL-CUSTOMER'; name = 'Demo Retail Customer'; email = 'retail@example.invalid'; active = $true; version = '0'}
    $trade = Save-Step 'trade customer' '/pos/customers' @{code = 'DEMO-TRADE'; name = 'Demo Trade Customer'; email = 'trade@example.invalid'; active = $true; version = '0'}
    function Product($sku, $name, $kind, $unit, $category, $price, $sell = $false, $lot = $false, $barcode = $null) {
        $u = @{unitId = $unit; toBaseFactor = '1'; sellingPrice = $price; isPurchaseDefault = $true; isSaleDefault = $sell; isActive = $true; expectedVersion = '0'; barcodes = @()}
        if ($barcode) { $u.barcodes = @(@{value = $barcode; isActive = $true; expectedVersion = '0'}) }
        $itemUnits = @($u)
        if ($sku -eq 'DEMO-OIL-500') {
            $itemUnits += @{unitId = $carton; toBaseFactor = '6'; sellingPrice = '4800'; isPurchaseDefault = $false; isSaleDefault = $false; isActive = $true; expectedVersion = '0'; barcodes = @(@{value = '4790000005033'; isActive = $true; expectedVersion = '0'})}
        }
        Save-Step $sku '/catalog/products' @{
            sku = $sku; name = $name; kind = $kind; baseUnitId = $unit; categoryId = $category; purchaseEnabled = $true; saleEnabled = $sell
            manufactureEnabled = ($kind -eq 'FINISHED'); trackingMode = $(if ($lot) {'LOT'}else{'NONE'})
            expiryRequired = $lot; isActive = $true; expectedVersion = '0'; units = $itemUnits; reason = $reason
        }
    }
    $raw = Product 'DEMO-RAW' 'Demo Coconut Kernel (kg)' 'RAW' $kg $rawCategory.id $null $false $true
    $bottle = Product 'DEMO-BOTTLE' 'Demo Empty 500 ml Bottle' 'PACKAGING' $each $packCategory.id $null
    $oil = Product 'DEMO-OIL-500' 'Demo Coconut Oil 500 ml' 'FINISHED' $each $finishedCategory.id '850' $true $true '4790000005019'
    $chips = Product 'DEMO-CHIPS-100' 'Demo Coconut Chips 100 g' 'FINISHED' $each $finishedCategory.id '350' $true $true '4790000005026'

    foreach ($member in @(Call-Api '/organization/users')) {
        if (!$member.isActive -or !$member.identityEnabled -or $member.role -notin @('STAFF','CASHIER')) { continue }
        $demoIds = @($store.id)
        if ($member.role -eq 'STAFF') { $demoIds += @($factory.id,$depot.id) }
        $grants = @(@($member.branchIds) + $demoIds | Where-Object { $_ } | Select-Object -Unique)
        $null = Save-Step "outlet grants $($member.membershipId)" "/organization/users/$($member.membershipId)" @{role = $member.role; isActive = $true; branchIds = $grants; expectedVersion = $member.version; reason = $reason} 'PUT'
    }

    function Receipt($key, $warehouse, $lines, $supplierId = $null) {
        $path = if ($supplierId) { '/inventory/goods-receipts' } else { '/inventory/opening-stock' }
        Save-Step $key $path @{operationId = ''; warehouseId = $warehouse.id; warehouseVersion = $warehouse.version; expectedCurrency = $currency; businessDate = $day; supplierId = $supplierId; notes = $reason; lines = $lines}
    }
    $null = Receipt 'factory opening' $source @(
        (Item-Line $raw '120' '160' 'DEMO-KERNEL-EARLY' $shortExpiry)
        (Item-Line $bottle '130' '45')
    )
    $null = Receipt 'retail opening' $retail @(
        (Item-Line $oil '30' '300' 'DEMO-OIL-SHELF' $shortExpiry)
        (Item-Line $chips '40' '115' 'DEMO-CHIPS-SHELF' $longExpiry)
    )
    $null = Receipt 'supplier goods receipt' $source @(
        (Item-Line $raw '70' '175' 'DEMO-KERNEL-LATER' $longExpiry)
        (Item-Line $raw '8' '175' 'DEMO-KERNEL-HOLD' $longExpiry 'HOLD')
    ) $supplier.id
    $null = Save-Step 'oil manufacturing' '/inventory/manufacturing/runs' @{
        operationId = ''; warehouseId = $source.id; warehouseVersion = $source.version; expectedCurrency = $currency; productionDate = $day
        reference = 'DEMO-PROD-01'; notes = $reason
        materials = @((Item-Line $raw '24' $null), (Item-Line $bottle '36' $null))
        output = (Item-Line $oil '36' $null 'DEMO-OIL-PROD' $longExpiry)
    }

    $transfer = Save-Step 'open transfer request' '/inventory/operations/transfers' @{
        operationId = ''; sourceWarehouseId = $source.id; destinationWarehouseId = $retail.id; reference = 'DEMO-TR-IN-TRANSIT'; notes = $reason
        lines = @((Item-Line $oil '14' $null))
    }
    $tr = "/inventory/operations/transfers/$($transfer.id)"
    $null = Save-Step 'reserve transfer stock' "$tr/confirm" @{operationId = ''; reason = $reason}
    if (!$steps.ContainsKey('dispatch transfer')) {
        $reservation = @((Call-Api $tr).reservations)[0]
        $null = Save-Step 'dispatch transfer' "$tr/dispatch" @{operationId = ''; reason = $reason; lines = @(@{id = $reservation.id; quantity = '14'})}
    }
    $allocation = @((Call-Api $tr).dispatches)[0]
    $null = Save-Step 'receive part of transfer' "$tr/receive" @{operationId = ''; reason = $reason; lines = @(@{id = $allocation.id; quantity = '10'; condition = 'AVAILABLE'})}
    $null = Save-Step 'draft transfer request' '/inventory/operations/transfers' @{
        operationId = ''; sourceWarehouseId = $source.id; destinationWarehouseId = $distribution.id; reference = 'DEMO-TR-DRAFT'; notes = $reason
        lines = @((Item-Line $oil '5' $null))
    }

    $incoming = Item-Line $chips '4' '115' 'DEMO-CHIPS-DAMAGED' $longExpiry 'DAMAGED'
    $null = Save-Step 'stock adjustment' '/inventory/operations/adjustments' @{operationId = ''; warehouseId = $retail.id; warehouseVersion = $retail.version; expectedCurrency = $currency; reason = $reason; incoming = $incoming}
    $damaged = Stock-Row $retail $chips 'DAMAGED' 'DEMO-CHIPS-DAMAGED'
    $null = Save-Step 'waste disposal' '/inventory/operations/waste' @{operationId = ''; warehouseId = $retail.id; warehouseVersion = $retail.version; expectedCurrency = $currency; reason = $reason; bucketId = $damaged.id; itemUnitId = $chips.units[0].id; itemVersion = $chips.product.version; unitVersion = $chips.units[0].version; quantity = '1'}
    $count = Save-Step 'start factory count' '/inventory/operations/counts' @{operationId = ''; warehouseId = $source.id}
    $countPath = "/inventory/operations/counts/$($count.id)"
    $countDetail = Call-Api $countPath
    $counts = @($countDetail.lines | ForEach-Object {
        $quantity = [decimal]$_.expected
        if ($_.sku -eq 'DEMO-BOTTLE' -and $_.condition -eq 'AVAILABLE' -and $quantity -gt 0) { $quantity -= 1 }
        @{bucketId = $_.bucketId; quantity = $quantity.ToString([Globalization.CultureInfo]::InvariantCulture); confirmZeroCost = $false}
    })
    $recorded = Save-Step 'save factory count' $countPath @{version = $countDetail.count.version; lines = $counts} 'PUT'
    $null = Save-Step 'complete factory count' "$countPath/complete" @{operationId = ''; version = $recorded.version; reason = $reason; expectedCurrency = $currency}

    $cashSale = Add-Sale 'walk-in cash sale' $retail $oil '2' $null '1700'
    $cashDetail = Call-Api "/pos/sales/$($cashSale.sale.id)"
    if (!$cashDetail.issues.Count) { throw 'The Administrator sale detail did not include original issue allocations.' }
    $null = Save-Step 'return and cash refund' "/pos/sales/$($cashSale.sale.id)/returns" @{
        operationId = ''; reason = $reason; lines = @(@{issueId = $cashDetail.issues[0].id; baseQuantity = '1'; condition = 'HOLD'})
        refund = @{method = 'CASH'; amount = '850'}
    }
    $null = Add-Sale 'split payment sale' $retail $chips '3' $retailCustomer.id '400' '600' '50'
    $partial = Add-Sale 'trade sale with a balance' $retail $oil '4' $trade.id '1000'
    $null = Save-Step 'trade bank payment' "/pos/sales/$($partial.sale.id)/payments" @{operationId = ''; payment = @{method = 'BANK_MANUAL'; amount = '400'}}
    $checks = [ordered]@{}
    foreach ($endpoint in @('/inventory/reconcile','/inventory/operations/reconcile','/inventory/manufacturing/reconcile','/pos/reconcile')) {
        $checks[$endpoint] = @(Call-Api $endpoint).Count
        if ($checks[$endpoint] -ne 0) { throw "Reconciliation returned differences at $endpoint." }
    }
    Write-Host 'Coconut Demo dataset complete. Cashier checkout stock is at Demo Retail Shop.'
} finally {
    if ($authenticated) { try { $null = Call-Api '/auth/logout' 'POST' } catch {} }
}
