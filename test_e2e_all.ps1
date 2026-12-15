param(
    [string]$ServerUrl = "http://localhost:8888",
    [string]$Username = "KENNY",
    [string]$Password = "1111",
    [switch]$SkipServerStart
)

$ErrorActionPreference = "Stop"
$jsonContentType = "application/json"

$testResults = @()
$passCount = 0
$failCount = 0

function Test-ApiEndpoint {
    param(
        [string]$Name,
        [string]$Method,
        [string]$Endpoint,
        [hashtable]$Headers = @{},
        [object]$Body = $null,
        [string]$ExpectedType = "string"
    )
    
    $result = @{
        Name = $Name
        Method = $Method
        Endpoint = $Endpoint
        Status = "FAIL"
        Error = $null
    }
    
    try {
        $params = @{
            Uri = "$ServerUrl$Endpoint"
            Method = $Method
            Headers = $Headers
            ContentType = $jsonContentType
        }
        if ($Body) {
            $params.Body = $Body | ConvertTo-Json -Depth 10
        }
        
        $response = Invoke-RestMethod @params
        
        $result.Status = "PASS"
        $result.Response = $response
        $script:passCount++
    }
    catch {
        $result.Error = $_.Exception.Message
        $script:failCount++
    }
    
    $script:testResults += $result
    return $result
}

function Get-AuthToken {
    $body = @{
        username = $Username
        password = $Password
    } | ConvertTo-Json
    
    $response = Invoke-RestMethod -Uri "$ServerUrl/login" -Method Post -Body $body -ContentType $jsonContentType
    return $response.token
}

function Test-ResponseHasField {
    param(
        [string]$Name,
        [object]$Response,
        [string]$FieldName
    )

    $rows = @($Response)
    $hasField = $false
    if ($rows.Count -gt 0 -and $rows[0] -ne $null) {
        $hasField = $rows[0].PSObject.Properties.Match($FieldName).Count -gt 0
    }

    $status = if ($hasField) { "PASS" } else { "FAIL" }
    if ($hasField) { $script:passCount++ } else { $script:failCount++ }
    $script:testResults += @{
        Name = $Name
        Method = "CHECK"
        Endpoint = $Name
        Status = $status
        Error = $(if (-not $hasField) { "Field '$FieldName' not found in response" } else { $null })
    }
    Write-Host "   ${status}: $Name (field: $FieldName)" -ForegroundColor $(if($hasField){"Green"}else{"Red"})
}

Write-Host "========================================" -ForegroundColor Cyan
Write-Host "AutoCount E2E Test Script" -ForegroundColor Cyan
Write-Host "========================================" -ForegroundColor Cyan

if (-not $SkipServerStart) {
    Write-Host "`nStarting API server..." -ForegroundColor Yellow
    
    $scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Definition
    if ([string]::IsNullOrEmpty($scriptDir)) { $scriptDir = $PWD.Path }
    $exePath = Join-Path $scriptDir "MyAutocount\bin\Release\net48\MyAutocount.exe"
    
    if (Test-Path $exePath) {
        if ([Environment]::OSVersion.Platform -eq "Unix" -or [Environment]::OSVersion.Platform -eq "MacOSX") {
            Write-Host "Running on non-Windows OS. Skipping Start-Process for .exe" -ForegroundColor Yellow
        } else {
            Start-Process $exePath -PassThru | Out-Null
            Start-Sleep -Seconds 3
        }
    } else {
        Write-Host "ERROR:exe not found at $exePath" -ForegroundColor Red
        exit 1
    }
}

Write-Host "`n1. Testing Login..." -ForegroundColor Yellow
$token = Get-AuthToken
$headers = @{"Authorization" = "Bearer $token"}
Write-Host "   Login OK, token received" -ForegroundColor Green

$timestamp = Get-Date -Format "yyyyMMddHHmmss"

Write-Host "`n========================================" -ForegroundColor Cyan
Write-Host "ROOT DATA TESTS" -ForegroundColor Cyan
Write-Host "========================================" -ForegroundColor Cyan

Write-Host "`n2. Testing SalesAgent..." -ForegroundColor Yellow
$testAgentCode = "SA$($timestamp.Substring(8))"

$result = Test-ApiEndpoint -Name "GET SalesAgent/getAll" -Method Get -Endpoint "/SalesAgent/getAll" -Headers $headers
Write-Host "   $($result.Status): GET /SalesAgent/getAll" -ForegroundColor $(if($result.Status -eq "PASS"){"Green"}else{"Red"})

$result = Test-ApiEndpoint -Name "POST SalesAgent/add" -Method Post -Endpoint "/SalesAgent/add" -Headers $headers -Body @{
    agentCode = $testAgentCode
    agentName = "Test Agent $timestamp"
}
Write-Host "   $($result.Status): POST /SalesAgent/add" -ForegroundColor $(if($result.Status -eq "PASS"){"Green"}else{"Red"})

if ($result.Status -eq "PASS") {
    $result = Test-ApiEndpoint -Name "GET SalesAgent/getSingle" -Method Get -Endpoint "/SalesAgent/getSingle/$testAgentCode" -Headers $headers
    Write-Host "   $($result.Status): GET /SalesAgent/getSingle/$testAgentCode" -ForegroundColor $(if($result.Status -eq "PASS"){"Green"}else{"Red"})
    
    $result = Test-ApiEndpoint -Name "PUT SalesAgent/edit" -Method Put -Endpoint "/SalesAgent/edit" -Headers $headers -Body @{
        agentCode = $testAgentCode
        agentName = "Updated Agent $timestamp"
    }
    Write-Host "   $($result.Status): PUT /SalesAgent/edit" -ForegroundColor $(if($result.Status -eq "PASS"){"Green"}else{"Red"})
    
    $result = Test-ApiEndpoint -Name "DELETE SalesAgent/delete" -Method Delete -Endpoint "/SalesAgent/delete/$testAgentCode" -Headers $headers
    Write-Host "   $($result.Status): DELETE /SalesAgent/delete/$testAgentCode" -ForegroundColor $(if($result.Status -eq "PASS"){"Green"}else{"Red"})
}

Write-Host "`n3. Testing StockGroup..." -ForegroundColor Yellow
$testGroupCode = "SG$($timestamp.Substring(8))"
$glCode = "5100-0001"

$result = Test-ApiEndpoint -Name "GET StockGroup/getAll" -Method Get -Endpoint "/StockGroup/getAll" -Headers $headers
Write-Host "   $($result.Status): GET /StockGroup/getAll" -ForegroundColor $(if($result.Status -eq "PASS"){"Green"}else{"Red"})

$result = Test-ApiEndpoint -Name "POST StockGroup/add" -Method Post -Endpoint "/StockGroup/add" -Headers $headers -Body @{
    itemGroup = $testGroupCode
    description = "Test Group $timestamp"
    stockCodes = @{
        SalesCode = $glCode
        CashSalesCode = $glCode
        SalesReturnCode = $glCode
        SalesDiscountCode = $glCode
        PurchaseCode = $glCode
        CashPurchaseCode = $glCode
        PurchaseReturnCode = $glCode
        PurchaseDiscountCode = $glCode
        BalanceStockCode = $glCode
    }
}
Write-Host "   $($result.Status): POST /StockGroup/add" -ForegroundColor $(if($result.Status -eq "PASS"){"Green"}else{"Red"})

if ($result.Status -eq "PASS") {
    $result = Test-ApiEndpoint -Name "GET StockGroup/getSingle" -Method Get -Endpoint "/StockGroup/getSingle/$testGroupCode" -Headers $headers
    Write-Host "   $($result.Status): GET /StockGroup/getSingle/$testGroupCode" -ForegroundColor $(if($result.Status -eq "PASS"){"Green"}else{"Red"})
    
    $result = Test-ApiEndpoint -Name "PUT StockGroup/edit" -Method Put -Endpoint "/StockGroup/edit" -Headers $headers -Body @{
        itemGroup = $testGroupCode
        description = "Updated Group $timestamp"
        stockCodes = @{
            SalesCode = $glCode
            CashSalesCode = $glCode
            SalesReturnCode = $glCode
            SalesDiscountCode = $glCode
            PurchaseCode = $glCode
            CashPurchaseCode = $glCode
            PurchaseReturnCode = $glCode
            PurchaseDiscountCode = $glCode
            BalanceStockCode = $glCode
        }
    }
    Write-Host "   $($result.Status): PUT /StockGroup/edit" -ForegroundColor $(if($result.Status -eq "PASS"){"Green"}else{"Red"})
    
    $result = Test-ApiEndpoint -Name "DELETE StockGroup/delete" -Method Delete -Endpoint "/StockGroup/delete/$testGroupCode" -Headers $headers
    Write-Host "   $($result.Status): DELETE /StockGroup/delete/$testGroupCode" -ForegroundColor $(if($result.Status -eq "PASS"){"Green"}else{"Red"})
}

Write-Host "`n4. Testing StockItem..." -ForegroundColor Yellow
$testItemCode = "TI$timestamp"

$result = Test-ApiEndpoint -Name "GET StockItem/getAll" -Method Get -Endpoint "/StockItem/getAll" -Headers $headers
Write-Host "   $($result.Status): GET /StockItem/getAll" -ForegroundColor $(if($result.Status -eq "PASS"){"Green"}else{"Red"})

$result = Test-ApiEndpoint -Name "POST StockItem/add" -Method Post -Endpoint "/StockItem/add" -Headers $headers -Body @{
    itemCode = $testItemCode
    description = "Test Item $timestamp"
    uom = "UNT"
    unitCost = "10.00"
    price = "20.00"
    costingMethod = "0"
    itemGroup = "01"
    leadTime = "0"
    dutyRate = "0"
}
Write-Host "   $($result.Status): POST /StockItem/add" -ForegroundColor $(if($result.Status -eq "PASS"){"Green"}else{"Red"})

if ($result.Status -eq "PASS") {
    $result = Test-ApiEndpoint -Name "GET StockItem/getSingle" -Method Get -Endpoint "/StockItem/getSingle/$testItemCode" -Headers $headers
    Write-Host "   $($result.Status): GET /StockItem/getSingle/$testItemCode" -ForegroundColor $(if($result.Status -eq "PASS"){"Green"}else{"Red"})
    
    $result = Test-ApiEndpoint -Name "PUT StockItem/edit" -Method Put -Endpoint "/StockItem/edit" -Headers $headers -Body @{
        itemCode = $testItemCode
        description = "Updated Item $timestamp"
        uom = "UNT"
        unitCost = "15.00"
        price = "25.00"
        costingMethod = "0"
        itemGroup = "01"
        leadTime = "0"
        dutyRate = "0"
    }
    Write-Host "   $($result.Status): PUT /StockItem/edit" -ForegroundColor $(if($result.Status -eq "PASS"){"Green"}else{"Red"})
    
    $result = Test-ApiEndpoint -Name "DELETE StockItem/delete" -Method Delete -Endpoint "/StockItem/delete/$testItemCode" -Headers $headers
    Write-Host "   $($result.Status): DELETE /StockItem/delete/$testItemCode" -ForegroundColor $(if($result.Status -eq "PASS"){"Green"}else{"Red"})
}

Write-Host "`n5. Testing Debtor..." -ForegroundColor Yellow
$testDebtorCode = "2200-T$($timestamp.Substring(10))"

$result = Test-ApiEndpoint -Name "GET Debtor/getAll" -Method Get -Endpoint "/Debtor/getAll" -Headers $headers
Write-Host "   $($result.Status): GET /Debtor/getAll" -ForegroundColor $(if($result.Status -eq "PASS"){"Green"}else{"Red"})

if ($result.Status -eq "PASS") {
    Test-ResponseHasField -Name "Debtor getAll IsActive" -Response $result.Response -FieldName "IsActive"
}

$result = Test-ApiEndpoint -Name "POST Debtor/add" -Method Post -Endpoint "/Debtor/add" -Headers $headers -Body @{
    debtorCode = $testDebtorCode
    companyName = "Test Company $timestamp"
    billingAddress1 = "Test Address 1"
    billingAddress2 = "Test Address 2"
    billingAddress3 = "Test City"
    billingAddress4 = "12345"
    deliveryAddress1 = "Delivery Address 1"
    deliveryAddress2 = "Delivery Address 2"
    deliveryAddress3 = "Delivery City"
    deliveryAddress4 = "12345"
    phone = "0123456789"
    mobile = "0123456789"
    fax = "0123456789"
    emailAddress = "test@test.com"
    attention = "Test Person"
    businessNature = "Trading"
    creditTerm = "C.O.D"
    statementType = "O"
    agingOn = "I"
    creditLimit = 10000
    overdueLimit = 1000
}
Write-Host "   $($result.Status): POST /Debtor/add" -ForegroundColor $(if($result.Status -eq "PASS"){"Green"}else{"Red"})

if ($result.Status -eq "PASS") {
    $result = Test-ApiEndpoint -Name "GET Debtor/getSingle" -Method Get -Endpoint "/Debtor/getSingle/$testDebtorCode" -Headers $headers
    Write-Host "   $($result.Status): GET /Debtor/getSingle/$testDebtorCode" -ForegroundColor $(if($result.Status -eq "PASS"){"Green"}else{"Red"})

    if ($result.Status -eq "PASS") {
        Test-ResponseHasField -Name "Debtor getSingle IsActive" -Response $result.Response -FieldName "IsActive"
    }
    
    $result = Test-ApiEndpoint -Name "PUT Debtor/edit" -Method Put -Endpoint "/Debtor/edit" -Headers $headers -Body @{
        debtorCode = $testDebtorCode
        companyName = "Updated Company $timestamp"
        billingAddress1 = "Updated Address 1"
        billingAddress2 = "Updated Address 2"
        billingAddress3 = "Updated City"
        billingAddress4 = "54321"
        deliveryAddress1 = "Updated Delivery 1"
        deliveryAddress2 = "Updated Delivery 2"
        deliveryAddress3 = "Updated Delivery City"
        deliveryAddress4 = "54321"
        phone = "9876543210"
        mobile = "9876543210"
        fax = "9876543210"
        emailAddress = "updated@test.com"
        attention = "Updated Person"
        businessNature = "Services"
        creditTerm = "C.O.D"
        statementType = "O"
        agingOn = "I"
        creditLimit = 20000
        overdueLimit = 2000
    }
    Write-Host "   $($result.Status): PUT /Debtor/edit" -ForegroundColor $(if($result.Status -eq "PASS"){"Green"}else{"Red"})
    
    $result = Test-ApiEndpoint -Name "DELETE Debtor/delete" -Method Delete -Endpoint "/Debtor/delete/$testDebtorCode" -Headers $headers
    Write-Host "   $($result.Status): DELETE /Debtor/delete/$testDebtorCode" -ForegroundColor $(if($result.Status -eq "PASS"){"Green"}else{"Red"})
}

Write-Host "`n6. Testing Creditor..." -ForegroundColor Yellow
$testCreditorCode = "3100-T$($timestamp.Substring(10))"

$result = Test-ApiEndpoint -Name "GET Creditor/getAll" -Method Get -Endpoint "/Creditor/getAll" -Headers $headers
Write-Host "   $($result.Status): GET /Creditor/getAll" -ForegroundColor $(if($result.Status -eq "PASS"){"Green"}else{"Red"})

if ($result.Status -eq "PASS") {
    Test-ResponseHasField -Name "Creditor getAll IsActive" -Response $result.Response -FieldName "IsActive"
}

$result = Test-ApiEndpoint -Name "POST Creditor/add" -Method Post -Endpoint "/Creditor/add" -Headers $headers -Body @{
    creditorCode = $testCreditorCode
    companyName = "Test Supplier $timestamp"
    billingAddress1 = "Test Address 1"
    billingAddress2 = "Test Address 2"
    billingAddress3 = "Test City"
    billingAddress4 = "12345"
    phone = "0123456789"
    mobile = "0123456789"
    fax = "0123456789"
    emailAddress = "supplier@test.com"
    attention = "Test Person"
    businessNature = "Trading"
    creditTerm = "C.O.D"
    statementType = "O"
    agingOn = "I"
    creditLimit = 10000
    overdueLimit = 1000
}
Write-Host "   $($result.Status): POST /Creditor/add" -ForegroundColor $(if($result.Status -eq "PASS"){"Green"}else{"Red"})

if ($result.Status -eq "PASS") {
    $result = Test-ApiEndpoint -Name "GET Creditor/getSingle" -Method Get -Endpoint "/Creditor/getSingle/$testCreditorCode" -Headers $headers
    Write-Host "   $($result.Status): GET /Creditor/getSingle/$testCreditorCode" -ForegroundColor $(if($result.Status -eq "PASS"){"Green"}else{"Red"})

    if ($result.Status -eq "PASS") {
        Test-ResponseHasField -Name "Creditor getSingle IsActive" -Response $result.Response -FieldName "IsActive"
    }
    
    $result = Test-ApiEndpoint -Name "PUT Creditor/edit" -Method Put -Endpoint "/Creditor/edit" -Headers $headers -Body @{
        creditorCode = $testCreditorCode
        companyName = "Updated Supplier $timestamp"
        billingAddress1 = "Updated Address 1"
        billingAddress2 = "Updated Address 2"
        billingAddress3 = "Updated City"
        billingAddress4 = "54321"
        phone = "9876543210"
        mobile = "9876543210"
        fax = "9876543210"
        emailAddress = "updated@supplier.com"
        attention = "Updated Person"
        businessNature = "Services"
        creditTerm = "Net 60"
        statementType = "O"
        agingOn = "I"
        creditLimit = 20000
        overdueLimit = 2000
    }
    Write-Host "   $($result.Status): PUT /Creditor/edit" -ForegroundColor $(if($result.Status -eq "PASS"){"Green"}else{"Red"})
    
    $result = Test-ApiEndpoint -Name "DELETE Creditor/delete" -Method Delete -Endpoint "/Creditor/delete/$testCreditorCode" -Headers $headers
    Write-Host "   $($result.Status): DELETE /Creditor/delete/$testCreditorCode" -ForegroundColor $(if($result.Status -eq "PASS"){"Green"}else{"Red"})
}

Write-Host "`n7. Testing StockLocation..." -ForegroundColor Yellow
$testLocationCode = "WH$($timestamp.Substring(10))"

$result = Test-ApiEndpoint -Name "GET StockLocation/getAll" -Method Get -Endpoint "/StockLocation/getAll" -Headers $headers
Write-Host "   $($result.Status): GET /StockLocation/getAll" -ForegroundColor $(if($result.Status -eq "PASS"){"Green"}else{"Red"})

$result = Test-ApiEndpoint -Name "GET StockLocation/count" -Method Get -Endpoint "/StockLocation/count" -Headers $headers
Write-Host "   $($result.Status): GET /StockLocation/count" -ForegroundColor $(if($result.Status -eq "PASS"){"Green"}else{"Red"})

$result = Test-ApiEndpoint -Name "POST StockLocation/add" -Method Post -Endpoint "/StockLocation/add" -Headers $headers -Body @{
    locationCode = $testLocationCode
    description = "Test Warehouse $timestamp"
    description2 = "Secondary description"
    address1 = "123 Industrial Road"
    address2 = "Kawasan Perindustrian"
    address3 = "Penang"
    address4 = "12000"
    phone = "04-1234567"
    fax = "04-1234568"
    contact = "Mr. Tan"
}
Write-Host "   $($result.Status): POST /StockLocation/add" -ForegroundColor $(if($result.Status -eq "PASS"){"Green"}else{"Red"})

if ($result.Status -eq "PASS") {
    $result = Test-ApiEndpoint -Name "GET StockLocation/getSingle" -Method Get -Endpoint "/StockLocation/getSingle/$testLocationCode" -Headers $headers
    Write-Host "   $($result.Status): GET /StockLocation/getSingle/$testLocationCode" -ForegroundColor $(if($result.Status -eq "PASS"){"Green"}else{"Red"})
    
    $result = Test-ApiEndpoint -Name "PUT StockLocation/edit" -Method Put -Endpoint "/StockLocation/edit" -Headers $headers -Body @{
        locationCode = $testLocationCode
        description = "Updated Warehouse $timestamp"
        phone = "04-7654321"
    }
    Write-Host "   $($result.Status): PUT /StockLocation/edit" -ForegroundColor $(if($result.Status -eq "PASS"){"Green"}else{"Red"})
    
    $result = Test-ApiEndpoint -Name "DELETE StockLocation/delete" -Method Delete -Endpoint "/StockLocation/delete/$testLocationCode" -Headers $headers
    Write-Host "   $($result.Status): DELETE /StockLocation/delete/$testLocationCode" -ForegroundColor $(if($result.Status -eq "PASS"){"Green"}else{"Red"})
}

Write-Host "`n========================================" -ForegroundColor Cyan
Write-Host "TRANSACTION TESTS" -ForegroundColor Cyan
Write-Host "========================================" -ForegroundColor Cyan

Write-Host "`n8. Testing SalesInvoice..." -ForegroundColor Yellow
$testInvDocNo = "INV-$timestamp"

$result = Test-ApiEndpoint -Name "GET SalesInvoice/getAll" -Method Get -Endpoint "/SalesInvoice/getAll" -Headers $headers
Write-Host "   $($result.Status): GET /SalesInvoice/getAll" -ForegroundColor $(if($result.Status -eq "PASS"){"Green"}else{"Red"})

$result = Test-ApiEndpoint -Name "POST SalesInvoice/add (simple)" -Method Post -Endpoint "/SalesInvoice/add" -Headers $headers -Body @{
    debtorCode = "2200-J001"
    date = (Get-Date).ToString("dd-MM-yyyy")
    shipInfo = "Test Ship Info"
    detailList = @(
        @{
            itemCode = "01Z01Z01001BLU"
            uom = "UNT"
            quantity = 10
            unitPrice = 10.00
            discount = "0"
        }
    )
}
Write-Host "   $($result.Status): POST /SalesInvoice/add" -ForegroundColor $(if($result.Status -eq "PASS"){"Green"}else{"Red"})

if ($result.Status -eq "PASS" -and $result.Response) {
    # /add answers JSON {success, docNo, message} (v1.0.21+); fall back to the old plain-text "added: " parse
    $savedDocNo = $result.Response.docNo
    if ([string]::IsNullOrEmpty($savedDocNo)) { $savedDocNo = $result.Response -replace ".*added: ", "" }
    
    $result = Test-ApiEndpoint -Name "GET SalesInvoice/getSingle" -Method Get -Endpoint "/SalesInvoice/getSingle/$savedDocNo" -Headers $headers
    Write-Host "   $($result.Status): GET /SalesInvoice/getSingle/$savedDocNo" -ForegroundColor $(if($result.Status -eq "PASS"){"Green"}else{"Red"})

    Test-ResponseHasField -Name "GET SalesInvoice/getSingle includes SourceDocNos" -Response $result.Response -FieldName "SourceDocNos"

    $result = Test-ApiEndpoint -Name "GET SalesInvoice/getAll OData filter" -Method Get -Endpoint "/SalesInvoice/getAll?`$top=10&`$filter=DocNo%20eq%20'$savedDocNo'" -Headers $headers
    Write-Host "   $($result.Status): GET /SalesInvoice/getAll?`$filter=DocNo eq '$savedDocNo'" -ForegroundColor $(if($result.Status -eq "PASS"){"Green"}else{"Red"})

    $result = Test-ApiEndpoint -Name "GET SalesInvoice/count OData filter" -Method Get -Endpoint "/SalesInvoice/count?`$filter=DocNo%20eq%20'$savedDocNo'" -Headers $headers
    $countOk = ($result.Status -eq "PASS") -and ($result.Response.count -eq 1)
    $status = if ($countOk) { "PASS" } else { "FAIL" }
    if ($countOk) { $passCount++ } else { $failCount++ }
    $testResults += @{ Name = "GET SalesInvoice/count filtered returns 1"; Method = "CHECK"; Endpoint = "/SalesInvoice/count"; Status = $status; Error = $(if (-not $countOk) { "Expected count=1, got: $($result.Response.count) ($($result.Error))" } else { $null }) }
    Write-Host "   ${status}: GET /SalesInvoice/count?`$filter=DocNo eq '$savedDocNo' (expect count=1)" -ForegroundColor $(if($countOk){"Green"}else{"Red"})

    $result = Test-ApiEndpoint -Name "GET SalesInvoice/getSingle (DO-linked)" -Method Get -Endpoint "/SalesInvoice/getSingle/IV-26-06-00001" -Headers $headers
    $linkedRows = @($result.Response)
    if ($result.Status -eq "PASS" -and $linkedRows.Count -gt 0 -and $linkedRows[0] -ne $null) {
        $srcDocs = [string]$linkedRows[0].SourceDocNos
        $linkedOk = $srcDocs -like "*DO-*"
        $status = if ($linkedOk) { "PASS" } else { "FAIL" }
        if ($linkedOk) { $passCount++ } else { $failCount++ }
        $testResults += @{ Name = "GET SalesInvoice/getSingle DO-linked SourceDocNos"; Method = "CHECK"; Endpoint = "/SalesInvoice/getSingle/IV-26-06-00001"; Status = $status; Error = $(if (-not $linkedOk) { "SourceDocNos has no DO reference: [$srcDocs]" } else { $null }) }
        Write-Host "   ${status}: SourceDocNos for IV-26-06-00001 = [$srcDocs]" -ForegroundColor $(if($linkedOk){"Green"}else{"Red"})
    } else {
        Write-Host "   SKIP: IV-26-06-00001 not found in database, skipping DO-link check" -ForegroundColor Yellow
    }
    
    $result = Test-ApiEndpoint -Name "GET SalesInvoice/getDetail" -Method Get -Endpoint "/SalesInvoice/getDetail/$savedDocNo" -Headers $headers
    Write-Host "   $($result.Status): GET /SalesInvoice/getDetail/$savedDocNo" -ForegroundColor $(if($result.Status -eq "PASS"){"Green"}else{"Red"})
    
    $result = Test-ApiEndpoint -Name "DELETE SalesInvoice/delete" -Method Delete -Endpoint "/SalesInvoice/delete/$savedDocNo" -Headers $headers
    Write-Host "   $($result.Status): DELETE /SalesInvoice/delete/$savedDocNo" -ForegroundColor $(if($result.Status -eq "PASS"){"Green"}else{"Red"})
}

Write-Host "`n9. Testing StockAdjustment..." -ForegroundColor Yellow
$testAdjDocNo = "ADJ-$timestamp"

$result = Test-ApiEndpoint -Name "GET StockAdjustment/getAll" -Method Get -Endpoint "/StockAdjustment/getAll" -Headers $headers
Write-Host "   $($result.Status): GET /StockAdjustment/getAll" -ForegroundColor $(if($result.Status -eq "PASS"){"Green"}else{"Red"})

$result = Test-ApiEndpoint -Name "GET StockAdjustment/count" -Method Get -Endpoint "/StockAdjustment/count" -Headers $headers
Write-Host "   $($result.Status): GET /StockAdjustment/count" -ForegroundColor $(if($result.Status -eq "PASS"){"Green"}else{"Red"})

$result = Test-ApiEndpoint -Name "POST StockAdjustment/add" -Method Post -Endpoint "/StockAdjustment/add" -Headers $headers -Body @{
    docNo = $testAdjDocNo
    dateString = (Get-Date).ToString("dd-MM-yyyy")
    description = "Test Stock Adjustment $timestamp"
    refDocNo = "REF-$timestamp"
    detailList = @(
        @{
            itemCode = "01Z01Z01001BLU"
            uom = "UNT"
            quantity = 5
            unitCost = 10.00
        }
    )
}
Write-Host "   $($result.Status): POST /StockAdjustment/add" -ForegroundColor $(if($result.Status -eq "PASS"){"Green"}else{"Red"})

if ($result.Status -eq "PASS") {
    $result = Test-ApiEndpoint -Name "GET StockAdjustment/getSingle" -Method Get -Endpoint "/StockAdjustment/getSingle/$testAdjDocNo" -Headers $headers
    Write-Host "   $($result.Status): GET /StockAdjustment/getSingle/$testAdjDocNo" -ForegroundColor $(if($result.Status -eq "PASS"){"Green"}else{"Red"})
    
    $result = Test-ApiEndpoint -Name "GET StockAdjustment/getDetail" -Method Get -Endpoint "/StockAdjustment/getDetail/$testAdjDocNo" -Headers $headers
    Write-Host "   $($result.Status): GET /StockAdjustment/getDetail/$testAdjDocNo" -ForegroundColor $(if($result.Status -eq "PASS"){"Green"}else{"Red"})
    
    $result = Test-ApiEndpoint -Name "DELETE StockAdjustment/delete" -Method Delete -Endpoint "/StockAdjustment/delete/$testAdjDocNo" -Headers $headers
    Write-Host "   $($result.Status): DELETE /StockAdjustment/delete/$testAdjDocNo" -ForegroundColor $(if($result.Status -eq "PASS"){"Green"}else{"Red"})
}

Write-Host "`n10. Testing Receipt / Payment / PurchaseInvoice (read)..." -ForegroundColor Yellow

foreach ($ep in @("/Receipt/getAll", "/Receipt/count", "/Payment/getAll", "/Payment/count", "/PurchaseInvoice/getAll", "/PurchaseInvoice/count")) {
    $result = Test-ApiEndpoint -Name "GET $ep" -Method Get -Endpoint $ep -Headers $headers
    Write-Host "   $($result.Status): GET $ep" -ForegroundColor $(if($result.Status -eq "PASS"){"Green"}else{"Red"})
}

foreach ($ep in @("/Receipt/getKnockOff?docNo=NONEXISTENT", "/Payment/getKnockOff?docNo=NONEXISTENT")) {
    $result = Test-ApiEndpoint -Name "GET $ep (empty)" -Method Get -Endpoint $ep -Headers $headers
    Write-Host "   $($result.Status): GET $ep" -ForegroundColor $(if($result.Status -eq "PASS"){"Green"}else{"Red"})
}

Write-Host "`n11. Testing Debtor ageing..." -ForegroundColor Yellow

$result = Test-ApiEndpoint -Name "GET Debtor/ageing" -Method Get -Endpoint "/Debtor/ageing" -Headers $headers
Write-Host "   $($result.Status): GET /Debtor/ageing" -ForegroundColor $(if($result.Status -eq "PASS"){"Green"}else{"Red"})

$result = Test-ApiEndpoint -Name "GET Debtor/ageing with debtorCode" -Method Get -Endpoint "/Debtor/ageing?debtorCode=2200-T001" -Headers $headers
Write-Host "   $($result.Status): GET /Debtor/ageing?debtorCode=2200-T001" -ForegroundColor $(if($result.Status -eq "PASS"){"Green"}else{"Red"})

Write-Host "`n12. Testing CashBook (read)..." -ForegroundColor Yellow

foreach ($ep in @("/CashBook/getAll", "/CashBook/count")) {
    $result = Test-ApiEndpoint -Name "GET $ep" -Method Get -Endpoint $ep -Headers $headers
    Write-Host "   $($result.Status): GET $ep" -ForegroundColor $(if($result.Status -eq "PASS"){"Green"}else{"Red"})
}

Write-Host "`n13. Testing PaymentMethod / Project / Department / Account / GL..." -ForegroundColor Yellow

foreach ($ep in @("/PaymentMethod/getAll", "/PaymentMethod/count", "/Project/getAll", "/Project/count", "/Department/getAll", "/Department/count", "/Account/getAll", "/Account/count", "/GL/getMovement", "/GL/getMovement?groupBy=month,project", "/TaxCode/getAll", "/TaxCode/count", "/TaxEntity/getAll", "/TaxEntity/count")) {
    $result = Test-ApiEndpoint -Name "GET $ep" -Method Get -Endpoint $ep -Headers $headers
    Write-Host "   $($result.Status): GET $ep" -ForegroundColor $(if($result.Status -eq "PASS"){"Green"}else{"Red"})
}

Write-Host "`n14. Testing GL/getEntries (ledger detail lines)..." -ForegroundColor Yellow

$result = Test-ApiEndpoint -Name "GET GL/getEntries" -Method Get -Endpoint "/GL/getEntries?accNo=5100-0001&fromDate=01-01-2026&toDate=31-12-2026&`$top=500" -Headers $headers
Write-Host "   $($result.Status): GET /GL/getEntries?accNo=5100-0001" -ForegroundColor $(if($result.Status -eq "PASS"){"Green"}else{"Red"})

if ($result.Status -eq "PASS") {
    Test-ResponseHasField -Name "GL getEntries has DocNo" -Response $result.Response -FieldName "DocNo"
    Test-ResponseHasField -Name "GL getEntries has HomeDR" -Response $result.Response -FieldName "HomeDR"

    # Totals from detail lines must equal getMovement for the same account + range, to the sen
    $entriesRows = @($result.Response)
    $entriesDR = ($entriesRows | Measure-Object -Property HomeDR -Sum).Sum
    $entriesCR = ($entriesRows | Measure-Object -Property HomeCR -Sum).Sum
    if ($null -eq $entriesDR) { $entriesDR = 0 }
    if ($null -eq $entriesCR) { $entriesCR = 0 }

    $moveResult = Test-ApiEndpoint -Name "GET GL/getMovement for compare" -Method Get -Endpoint "/GL/getMovement?fromDate=01-01-2026&toDate=31-12-2026&groupBy=month" -Headers $headers
    $moveRows = @($moveResult.Response | Where-Object { $_.AccNo -eq "5100-0001" })
    $moveDR = ($moveRows | Measure-Object -Property Debit -Sum).Sum
    $moveCR = ($moveRows | Measure-Object -Property Credit -Sum).Sum
    if ($null -eq $moveDR) { $moveDR = 0 }
    if ($null -eq $moveCR) { $moveCR = 0 }

    $matchOk = ([Math]::Round($entriesDR, 2) -eq [Math]::Round($moveDR, 2)) -and ([Math]::Round($entriesCR, 2) -eq [Math]::Round($moveCR, 2))
    $status = if ($matchOk) { "PASS" } else { "FAIL" }
    if ($matchOk) { $passCount++ } else { $failCount++ }
    $testResults += @{ Name = "GL getEntries totals match getMovement"; Method = "CHECK"; Endpoint = "/GL/getEntries"; Status = $status; Error = $(if (-not $matchOk) { "entries DR=$entriesDR CR=$entriesCR vs movement DR=$moveDR CR=$moveCR" } else { $null }) }
    Write-Host "   ${status}: entries DR=$entriesDR CR=$entriesCR vs movement DR=$moveDR CR=$moveCR" -ForegroundColor $(if($matchOk){"Green"}else{"Red"})

    # Paging: $top=1 returns exactly one row
    $pageResult = Test-ApiEndpoint -Name "GET GL/getEntries paged" -Method Get -Endpoint "/GL/getEntries?accNo=5100-0001&fromDate=01-01-2026&toDate=31-12-2026&`$top=1&`$skip=0" -Headers $headers
    $pageCount = @($pageResult.Response).Count
    $pageOk = ($pageResult.Status -eq "PASS") -and ($pageCount -eq 1)
    $status = if ($pageOk) { "PASS" } else { "FAIL" }
    if ($pageOk) { $passCount++ } else { $failCount++ }
    $testResults += @{ Name = "GL getEntries paging returns 1 row"; Method = "CHECK"; Endpoint = "/GL/getEntries"; Status = $status; Error = $(if (-not $pageOk) { "Expected 1 row, got $pageCount" } else { $null }) }
    Write-Host "   ${status}: paging returns $pageCount row(s)" -ForegroundColor $(if($pageOk){"Green"}else{"Red"})
}

Write-Host "`n15. Testing Update status (read-only)..." -ForegroundColor Yellow

$result = Test-ApiEndpoint -Name "GET Update/status" -Method Get -Endpoint "/Update/status" -Headers $headers
Write-Host "   $($result.Status): GET /Update/status" -ForegroundColor $(if($result.Status -eq "PASS"){"Green"}else{"Red"})

if ($result.Status -eq "PASS") {
    Test-ResponseHasField -Name "Update status has currentVersion" -Response $result.Response -FieldName "currentVersion"
    Test-ResponseHasField -Name "Update status has enabled" -Response $result.Response -FieldName "enabled"
}

$result = Test-ApiEndpoint -Name "POST Update/check (check-only)" -Method Post -Endpoint "/Update/check" -Headers $headers -Body @{
    apply = $false
}
Write-Host "   $($result.Status): POST /Update/check check-only" -ForegroundColor $(if($result.Status -eq "PASS"){"Green"}else{"Red"})

if ($result.Status -eq "PASS") {
    Test-ResponseHasField -Name "Update check has updateAvailable" -Response $result.Response -FieldName "updateAvailable"
}

# accNo is required: expect HTTP 500 with a clear message
try {
    Invoke-RestMethod -Uri "$ServerUrl/GL/getEntries?fromDate=01-01-2026" -Method Get -Headers $headers -ContentType $jsonContentType | Out-Null
    $testResults += @{ Name = "GL getEntries without accNo rejected"; Method = "CHECK"; Endpoint = "/GL/getEntries"; Status = "FAIL"; Error = "Expected an error, but the call succeeded" }
    $failCount++
    Write-Host "   FAIL: getEntries without accNo should have been rejected" -ForegroundColor Red
} catch {
    $testResults += @{ Name = "GL getEntries without accNo rejected"; Method = "CHECK"; Endpoint = "/GL/getEntries"; Status = "PASS"; Error = $null }
    $passCount++
    Write-Host "   PASS: getEntries without accNo rejected" -ForegroundColor Green
}

Write-Host "`n========================================" -ForegroundColor Cyan
Write-Host "TEST SUMMARY" -ForegroundColor Cyan
Write-Host "========================================" -ForegroundColor Cyan

Write-Host "`nTotal Tests: $($passCount + $failCount)" -ForegroundColor White
Write-Host "Passed: $passCount" -ForegroundColor Green
Write-Host "Failed: $failCount" -ForegroundColor Red

if ($failCount -eq 0) {
    Write-Host "`nAll tests PASSED!" -ForegroundColor Green
    exit 0
} else {
    Write-Host "`nSome tests FAILED!" -ForegroundColor Red
    Write-Host "`nFailed tests:" -ForegroundColor Yellow
    foreach ($r in $testResults) {
        if ($r.Status -eq "FAIL") {
            Write-Host "  - $($r.Method) $($r.Endpoint): $($r.Error)" -ForegroundColor Red
        }
    }
    exit 1
}