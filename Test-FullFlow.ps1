<#
.SYNOPSIS
    Automated End-to-End Scenario Test for LifeLink Blood Donation Management System.

.DESCRIPTION
    Tests the complete user lifecycle:
    1. User Registration (Donor with blood type A+ and Admin).
    2. Authentication & JWT Token Retrieval (Login endpoint).
    3. Admin Dashboard Analytics & Summary retrieval.
    4. Donor Profile & Geolocation Update (updating address and coordinates).
    5. Geolocation & Nearby Donor Search verification.
    6. Blood Donation Request Creation (Simulating urgent request for A+ blood).
    7. Notification Fan-out Verification (Verifying matched donor received the notification).
    8. Notification Acknowledgment (Marking notification as read).

.PARAMETER BaseUrl
    Base URL of the LifeLink API. Defaults to http://localhost:5156.

.EXAMPLE
    .\Test-FullFlow.ps1
    .\Test-FullFlow.ps1 -BaseUrl "https://localhost:7271"
#>

[CmdletBinding()]
param(
    [string]$BaseUrl = "http://localhost:5156"
)

$ErrorActionPreference = "Stop"

function Write-Step {
    param([string]$Message)
    Write-Host "`n>>> $Message" -ForegroundColor Cyan
}

function Write-Success {
    param([string]$Message)
    Write-Host "  [PASS] $Message" -ForegroundColor Green
}

function Write-Fail {
    param([string]$Message)
    Write-Host "  [FAIL] $Message" -ForegroundColor Red
    exit 1
}

$BaseUrl = $BaseUrl.TrimEnd('/')
$timestamp = [DateTimeOffset]::UtcNow.ToUnixTimeSeconds()
$randomSuffix = Get-Random -Minimum 100 -Maximum 999

# Unique test credentials
$adminEmail = "admin_${timestamp}_${randomSuffix}@lifelink-test.com"
$donorEmail = "donor_${timestamp}_${randomSuffix}@lifelink-test.com"
$password   = "TestSecureP@ss123!"

# 14-digit Egyptian National ID format
$adminNationalId = "1" + [string]$timestamp + [string]$randomSuffix
$donorNationalId = "2" + [string]$timestamp + [string]$randomSuffix

Write-Host "==========================================================" -ForegroundColor Magenta
Write-Host " LifeLink API - Automated End-to-End Test Suite" -ForegroundColor Magenta
Write-Host " Target API: $BaseUrl" -ForegroundColor Magenta
Write-Host " Timestamp : $(Get-Date -Format 'yyyy-MM-dd HH:mm:ss')" -ForegroundColor Magenta
Write-Host "==========================================================" -ForegroundColor Magenta

# ─────────────────────────────────────────────────────────────────────────────
# Step 0: Health Check
# ─────────────────────────────────────────────────────────────────────────────
Write-Step "Step 0: Checking API Server Connectivity..."
try {
    $swagger = Invoke-RestMethod -Uri "$BaseUrl/swagger/v1/swagger.json" -Method Get -TimeoutSec 5
    Write-Success "API is up and running. Swagger title: '$($swagger.info.title) $($swagger.info.version)'"
} catch {
    Write-Fail "API server is not reachable at $BaseUrl. Please ensure the API is running (e.g., 'dotnet run --project LifeLink.API')."
}

# ─────────────────────────────────────────────────────────────────────────────
# Step 1: User Registration (Admin & Donor)
# ─────────────────────────────────────────────────────────────────────────────
Write-Step "Step 1: Testing User Registration (POST /api/Auth/register)..."

# 1A: Register Admin User
$adminRegisterPayload = @{
    fullName    = "System Administrator"
    email       = $adminEmail
    password    = $password
    bloodType   = "O+"
    phoneNumber = "01011112222"
    gender      = 1 # Male
    nationalId  = $adminNationalId
    dateOfBirth = "1990-01-01T00:00:00Z"
    role        = "Admin"
    latitude    = 30.0444
    longitude   = 31.2357
} | ConvertTo-Json

$adminRegRes = Invoke-RestMethod -Uri "$BaseUrl/api/Auth/register" -Method Post -ContentType "application/json" -Body $adminRegisterPayload
if (-not $adminRegRes.token -or $adminRegRes.role -ne "Admin") {
    Write-Fail "Admin registration failed or invalid role returned."
}
$adminId = $adminRegRes.userId
Write-Success "Admin registered successfully (UserId: $adminId, Role: $($adminRegRes.role))."

# 1B: Register Donor User (Blood Type: A+)
$donorRegisterPayload = @{
    fullName    = "Tamer Al-Masri"
    email       = $donorEmail
    password    = $password
    bloodType   = "A+"
    phoneNumber = "01133334444"
    gender      = 1 # Male
    nationalId  = $donorNationalId
    dateOfBirth = "1996-07-20T00:00:00Z"
    role        = "Donor"
    latitude    = 30.0444
    longitude   = 31.2357
} | ConvertTo-Json

$donorRegRes = Invoke-RestMethod -Uri "$BaseUrl/api/Auth/register" -Method Post -ContentType "application/json" -Body $donorRegisterPayload
if (-not $donorRegRes.token -or $donorRegRes.role -ne "Donor") {
    Write-Fail "Donor registration failed or invalid role returned."
}
$donorId = $donorRegRes.userId
Write-Success "Donor registered successfully (UserId: $donorId, Role: $($donorRegRes.role), BloodType: A+)."

# ─────────────────────────────────────────────────────────────────────────────
# Step 2: Login & Authentication Token Retrieval
# ─────────────────────────────────────────────────────────────────────────────
Write-Step "Step 2: Testing User Login & Token Retrieval (POST /api/Auth/login)..."

$loginPayload = @{
    email    = $donorEmail
    password = $password
} | ConvertTo-Json

$donorLoginRes = Invoke-RestMethod -Uri "$BaseUrl/api/Auth/login" -Method Post -ContentType "application/json" -Body $loginPayload
$donorToken = $donorLoginRes.token

if ([string]::IsNullOrWhiteSpace($donorToken)) {
    Write-Fail "Login failed: JWT access token is empty."
}
Write-Success "Donor login succeeded. JWT token retrieved (Expires: $($donorLoginRes.expiration))."

# Login Admin to acquire fresh Admin token
$adminLoginPayload = @{
    email    = $adminEmail
    password = $password
} | ConvertTo-Json
$adminLoginRes = Invoke-RestMethod -Uri "$BaseUrl/api/Auth/login" -Method Post -ContentType "application/json" -Body $adminLoginPayload
$adminToken = $adminLoginRes.token
Write-Success "Admin login succeeded. JWT token retrieved."

$adminHeaders = @{ Authorization = "Bearer $adminToken" }
$donorHeaders = @{ Authorization = "Bearer $donorToken" }

# ─────────────────────────────────────────────────────────────────────────────
# Step 3: Test Dashboard & Analytics Endpoints
# ─────────────────────────────────────────────────────────────────────────────
Write-Step "Step 3: Testing Admin Dashboard Analytics (GET /api/Admin/dashboard/summary)..."

$dashboardSummary = Invoke-RestMethod -Uri "$BaseUrl/api/Admin/dashboard/summary" -Headers $adminHeaders -Method Get
Write-Success "Dashboard Summary retrieved successfully:"
Write-Host "    - Total Donors: $($dashboardSummary.totalDonors)" -ForegroundColor Gray
Write-Host "    - Total Hospitals: $($dashboardSummary.totalHospitals)" -ForegroundColor Gray
Write-Host "    - Active Requests: $($dashboardSummary.activeRequests)" -ForegroundColor Gray
Write-Host "    - Completed Donations: $($dashboardSummary.completedDonations)" -ForegroundColor Gray
Write-Host "    - Total Blood Stock Units: $($dashboardSummary.totalBloodStockUnits)" -ForegroundColor Gray

# Also verify donor eligibility check
$donorEligibility = Invoke-RestMethod -Uri "$BaseUrl/api/Users/$donorId/eligibility" -Headers $donorHeaders -Method Get
Write-Success "Donor Eligibility Check: Eligible=$($donorEligibility.isEligible) ('$($donorEligibility.statusMessage)')"

# ─────────────────────────────────────────────────────────────────────────────
# Step 4: Donor Profile & Geolocation Updates
# ─────────────────────────────────────────────────────────────────────────────
Write-Step "Step 4: Testing Profile & Geolocation Update (PUT /api/Users/{id})..."

$newLatitude  = 30.045000
$newLongitude = 31.236000
$newAddress   = "15 Tahrir Square, Downtown, Cairo"
$updatedName  = "Tamer Al-Masri (Verified Donor)"

$updateProfilePayload = @{
    fullName    = $updatedName
    phoneNumber = "01133339999"
    bloodType   = "A+"
    address     = $newAddress
    latitude    = $newLatitude
    longitude   = $newLongitude
    role        = "Donor"
    gender      = 1
    nationalId  = $donorNationalId
    isActive    = $true
} | ConvertTo-Json

# Send profile update using Admin privileges
$updateResponse = Invoke-WebRequest -Uri "$BaseUrl/api/Users/$donorId" -Headers $adminHeaders -Method Put -ContentType "application/json" -Body $updateProfilePayload
if ($updateResponse.StatusCode -ne 204) {
    Write-Fail "Profile update returned unexpected status code: $($updateResponse.StatusCode)"
}
Write-Success "Donor profile and geolocation updated (HTTP 204 NoContent)."

# Verify update via GET /api/Users/{id}
$verifiedDonor = Invoke-RestMethod -Uri "$BaseUrl/api/Users/$donorId" -Headers $adminHeaders -Method Get
if ($verifiedDonor.fullName -ne $updatedName -or [Math]::Round($verifiedDonor.latitude, 4) -ne [Math]::Round($newLatitude, 4)) {
    Write-Fail "Verified profile data does not match the updated values."
}
Write-Success "Profile verification confirmed: Name='$($verifiedDonor.fullName)', Address='$($verifiedDonor.address)', Coordinates=($($verifiedDonor.latitude), $($verifiedDonor.longitude))."

# Verify nearby-donors query finds the donor (URL-encode '+' as %2B in query parameters)
$encodedBloodType = [System.Uri]::EscapeDataString("A+")
$nearbyDonors = Invoke-RestMethod -Uri "$BaseUrl/api/Users/nearby-donors?latitude=30.0450&longitude=31.2360&bloodType=$encodedBloodType&maxDistanceKm=5" -Headers $donorHeaders -Method Get
$foundInNearby = $nearbyDonors | Where-Object { $_.id -eq $donorId }
if ($foundInNearby) {
    Write-Success "Geolocation search verified: Donor found within $($foundInNearby.distanceKm) km."
} else {
    Write-Fail "Donor not found in nearby-donors search."
}

# ─────────────────────────────────────────────────────────────────────────────
# Step 5: Simulate Requesting a Specific Blood Type (A+)
# ─────────────────────────────────────────────────────────────────────────────
Write-Step "Step 5: Simulating Blood Donation Request for 'A+' (POST /api/DonationRequests)..."

# Request location is ~0.15 km away from updated donor location (within 50 km broadcast radius)
$requestLatitude  = 30.0460
$requestLongitude = 31.2370
$patientName      = "Patient Fatima Nour"

$donationRequestPayload = @{
    userId            = $adminId
    patientName       = $patientName
    bloodTypeRequired = "A+"
    urgencyLevel      = "Urgent"
    latitude          = $requestLatitude
    longitude         = $requestLongitude
    expiresAt         = (Get-Date).AddDays(2).ToString("o")
    isExchange        = $false
} | ConvertTo-Json

$createdRequest = Invoke-RestMethod -Uri "$BaseUrl/api/DonationRequests" -Headers $adminHeaders -Method Post -ContentType "application/json" -Body $donationRequestPayload

if (-not $createdRequest.id -or $createdRequest.bloodTypeRequired -ne "A+") {
    Write-Fail "Blood request creation failed."
}
$requestId = $createdRequest.id
Write-Success "Blood donation request created: RequestId=$requestId, Patient='$($createdRequest.patientName)', BloodType='$($createdRequest.bloodTypeRequired)', Urgency='$($createdRequest.urgencyLevel)'."

# ─────────────────────────────────────────────────────────────────────────────
# Step 6: Verify Notification Sent to Matched Donor
# ─────────────────────────────────────────────────────────────────────────────
Write-Step "Step 6: Verifying Notification Sent to Matched Donor (GET /api/Notifications)..."

# Query notifications using the matched Donor's auth token
$notifications = Invoke-RestMethod -Uri "$BaseUrl/api/Notifications" -Headers $donorHeaders -Method Get

if (-not $notifications -or $notifications.Count -eq 0) {
    Write-Fail "No notifications were delivered to the matched donor (UserId: $donorId)."
}

# Find the notification for this specific request
$matchedNotification = $notifications | Where-Object { $_.message -like "*$patientName*" -or $_.title -like "*A+*" } | Select-Object -First 1

if (-not $matchedNotification) {
    Write-Fail "Notification for blood request #$requestId was not found in the donor's inbox."
}

Write-Success "Notification delivered to matched donor successfully!"
Write-Host "    - Notification ID: $($matchedNotification.id)" -ForegroundColor Gray
Write-Host "    - Title          : $($matchedNotification.title)" -ForegroundColor Gray
Write-Host "    - Message        : $($matchedNotification.message)" -ForegroundColor Gray
Write-Host "    - IsRead         : $($matchedNotification.isRead)" -ForegroundColor Gray
Write-Host "    - CreatedAt      : $($matchedNotification.createdAt)" -ForegroundColor Gray

# ─────────────────────────────────────────────────────────────────────────────
# Step 7: Acknowledge Notification (Mark as Read)
# ─────────────────────────────────────────────────────────────────────────────
Write-Step "Step 7: Testing Notification Acknowledgment (PUT /api/Notifications/{id}/read)..."

$readResponse = Invoke-WebRequest -Uri "$BaseUrl/api/Notifications/$($matchedNotification.id)/read" -Headers $donorHeaders -Method Put
if ($readResponse.StatusCode -ne 204) {
    Write-Fail "MarkAsRead endpoint returned unexpected status code: $($readResponse.StatusCode)"
}

# Verify notification status is now IsRead = true
$updatedNotifications = Invoke-RestMethod -Uri "$BaseUrl/api/Notifications" -Headers $donorHeaders -Method Get
$recheckedNotification = $updatedNotifications | Where-Object { $_.id -eq $matchedNotification.id }

if (-not $recheckedNotification.isRead) {
    Write-Fail "Notification IsRead flag did not update to true."
}
Write-Success "Notification marked as read verified (IsRead: $($recheckedNotification.isRead))."

# ─────────────────────────────────────────────────────────────────────────────
# Step 8: Donor Responds to Donation Request (Accept and Reject)
# ─────────────────────────────────────────────────────────────────────────────
Write-Step "Step 8: Testing Donor Response (POST /api/DonationRequests/{id}/respond)..."

# 8A: Donor accepts request
$acceptPayload = @{
    response = "Accept"
    notes    = "I can donate this afternoon at 3:00 PM."
} | ConvertTo-Json

$acceptRes = Invoke-RestMethod -Uri "$BaseUrl/api/DonationRequests/$requestId/respond" -Headers $donorHeaders -Method Post -ContentType "application/json" -Body $acceptPayload
if ($acceptRes.status -ne "Accepted" -or -not $acceptRes.scheduledDonationId) {
    Write-Fail "Donor accept response failed or status was not updated to Accepted."
}
Write-Success "Donor accepted request #$($requestId): Status='$($acceptRes.status)', ScheduledDonationId=$($acceptRes.scheduledDonationId)."

# Verify request status in database
$acceptedRequest = Invoke-RestMethod -Uri "$BaseUrl/api/DonationRequests/$requestId" -Headers $donorHeaders -Method Get
if ($acceptedRequest.status -ne "Accepted") {
    Write-Fail "Request status in database is '$($acceptedRequest.status)', expected 'Accepted'."
}
Write-Success "Database verification confirmed: Request #$($requestId) Status is '$($acceptedRequest.status)'."

# Verify requester received notification of acceptance
$requesterNotifs = Invoke-RestMethod -Uri "$BaseUrl/api/Notifications" -Headers $adminHeaders -Method Get
$acceptNotif = $requesterNotifs | Where-Object { $_.title -like "*$requestId*accepted*" -or ($_.title -like "*accepted*" -and $_.message -like "*$patientName*") } | Select-Object -First 1
if ($acceptNotif) {
    Write-Success "Requester notification confirmed: '$($acceptNotif.title)' - '$($acceptNotif.message)'"
} else {
    Write-Fail "Requester did not receive acceptance notification."
}

# 8B: Simulate rejection on a second request
$rejectionRequestPayload = @{
    userId            = $adminId
    patientName       = "Patient For Reject Test"
    bloodTypeRequired = "A+"
    urgencyLevel      = "Normal"
    latitude          = $requestLatitude
    longitude         = $requestLongitude
    expiresAt         = (Get-Date).AddDays(1).ToString("o")
    isExchange        = $false
} | ConvertTo-Json
$secondRequest = Invoke-RestMethod -Uri "$BaseUrl/api/DonationRequests" -Headers $adminHeaders -Method Post -ContentType "application/json" -Body $rejectionRequestPayload

# Donor rejects second request via POST /reject endpoint
$rejectPayload = @{
    notes = "Currently unable to travel due to work schedule."
} | ConvertTo-Json
$rejectRes = Invoke-RestMethod -Uri "$BaseUrl/api/DonationRequests/$($secondRequest.id)/reject" -Headers $donorHeaders -Method Post -ContentType "application/json" -Body $rejectPayload
if ($rejectRes.status -ne "Rejected") {
    Write-Fail "Donor reject response failed or status was not updated to Rejected."
}
Write-Success "Donor rejected request #$($secondRequest.id): Status='$($rejectRes.status)'."

# Verify second request status in database
$rejectedRequest = Invoke-RestMethod -Uri "$BaseUrl/api/DonationRequests/$($secondRequest.id)" -Headers $donorHeaders -Method Get
if ($rejectedRequest.status -ne "Rejected") {
    Write-Fail "Request status in database is '$($rejectedRequest.status)', expected 'Rejected'."
}
Write-Success "Database verification confirmed: Request #$($secondRequest.id) Status is '$($rejectedRequest.status)'."

# ─────────────────────────────────────────────────────────────────────────────
# Summary
# ─────────────────────────────────────────────────────────────────────────────
Write-Host "`n==========================================================" -ForegroundColor Green
Write-Host " ALL SCENARIO TESTS PASSED SUCCESSFULLY! (100% COMPLETE)" -ForegroundColor Green
Write-Host " 1. Admin & Donor Registration: PASSED" -ForegroundColor Green
Write-Host " 2. JWT Authentication & Login: PASSED" -ForegroundColor Green
Write-Host " 3. Dashboard Analytics & Summary: PASSED" -ForegroundColor Green
Write-Host " 4. Profile & Geolocation Updates: PASSED" -ForegroundColor Green
Write-Host " 5. Blood Donation Request (A+): PASSED" -ForegroundColor Green
Write-Host " 6. Donor Proximity Matching & Notification: PASSED" -ForegroundColor Green
Write-Host " 7. Notification Read Status Lifecycle: PASSED" -ForegroundColor Green
Write-Host " 8. Donor Response (Accept & Reject Status Updates): PASSED" -ForegroundColor Green
Write-Host "==========================================================" -ForegroundColor Green
