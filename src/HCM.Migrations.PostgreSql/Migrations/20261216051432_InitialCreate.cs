using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace HCM.Migrations.PostgreSql.Migrations
{
    /// <inheritdoc />
    public partial class InitialCreate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterDatabase()
                .Annotation("Npgsql:PostgresExtension:citext", ",,");

            migrationBuilder.CreateTable(
                name: "announcements",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    title = table.Column<string>(type: "text", nullable: false),
                    body = table.Column<string>(type: "text", nullable: false),
                    publishat = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    expiresat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    audiencetype = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    audiencevalues = table.Column<string>(type: "text", nullable: false),
                    ispinned = table.Column<bool>(type: "boolean", nullable: false),
                    sendpush = table.Column<bool>(type: "boolean", nullable: false),
                    imagefileid = table.Column<Guid>(type: "uuid", nullable: true),
                    createdat = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    createdby = table.Column<string>(type: "citext", nullable: true),
                    modifiedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    modifiedby = table.Column<string>(type: "citext", nullable: true),
                    isdeleted = table.Column<bool>(type: "boolean", nullable: false),
                    deletedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    deletedby = table.Column<string>(type: "citext", nullable: true),
                    rowversion = table.Column<byte[]>(type: "bytea", nullable: false),
                    tenantid = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_announcements", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "apikeys",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "citext", nullable: false),
                    prefix = table.Column<string>(type: "citext", maxLength: 20, nullable: false),
                    keyhash = table.Column<string>(type: "citext", maxLength: 100, nullable: false),
                    scopes = table.Column<string>(type: "text", nullable: false),
                    expiresat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    lastusedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    isrevoked = table.Column<bool>(type: "boolean", nullable: false),
                    createdat = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    createdby = table.Column<string>(type: "citext", nullable: true),
                    modifiedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    modifiedby = table.Column<string>(type: "citext", nullable: true),
                    isdeleted = table.Column<bool>(type: "boolean", nullable: false),
                    deletedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    deletedby = table.Column<string>(type: "citext", nullable: true),
                    rowversion = table.Column<byte[]>(type: "bytea", nullable: false),
                    tenantid = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_apikeys", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "approvaldelegations",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    fromuserid = table.Column<Guid>(type: "uuid", nullable: false),
                    touserid = table.Column<Guid>(type: "uuid", nullable: false),
                    startsat = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    endsat = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    subjecttypes = table.Column<string>(type: "text", nullable: false),
                    reason = table.Column<string>(type: "citext", nullable: true),
                    isactive = table.Column<bool>(type: "boolean", nullable: false),
                    createdat = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    createdby = table.Column<string>(type: "citext", nullable: true),
                    modifiedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    modifiedby = table.Column<string>(type: "citext", nullable: true),
                    isdeleted = table.Column<bool>(type: "boolean", nullable: false),
                    deletedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    deletedby = table.Column<string>(type: "citext", nullable: true),
                    rowversion = table.Column<byte[]>(type: "bytea", nullable: false),
                    tenantid = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_approvaldelegations", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "assetcategories",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "citext", nullable: false),
                    name = table.Column<string>(type: "text", nullable: false),
                    icon = table.Column<string>(type: "citext", nullable: false),
                    depreciationmethod = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    usefullifemonths = table.Column<int>(type: "integer", nullable: false),
                    salvagepercent = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    requireshandoversignature = table.Column<bool>(type: "boolean", nullable: false),
                    blocksfinalsettlement = table.Column<bool>(type: "boolean", nullable: false),
                    attributeschemajson = table.Column<string>(type: "citext", nullable: false),
                    isactive = table.Column<bool>(type: "boolean", nullable: false),
                    createdat = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    createdby = table.Column<string>(type: "citext", nullable: true),
                    modifiedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    modifiedby = table.Column<string>(type: "citext", nullable: true),
                    isdeleted = table.Column<bool>(type: "boolean", nullable: false),
                    deletedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    deletedby = table.Column<string>(type: "citext", nullable: true),
                    rowversion = table.Column<byte[]>(type: "bytea", nullable: false),
                    tenantid = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_assetcategories", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "assetrequests",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    employeeid = table.Column<Guid>(type: "uuid", nullable: false),
                    categoryid = table.Column<Guid>(type: "uuid", nullable: false),
                    justification = table.Column<string>(type: "citext", nullable: false),
                    neededby = table.Column<DateOnly>(type: "date", nullable: true),
                    status = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    workflowinstanceid = table.Column<Guid>(type: "uuid", nullable: true),
                    fulfilledassetid = table.Column<Guid>(type: "uuid", nullable: true),
                    fulfilledat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    createdat = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    createdby = table.Column<string>(type: "citext", nullable: true),
                    modifiedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    modifiedby = table.Column<string>(type: "citext", nullable: true),
                    isdeleted = table.Column<bool>(type: "boolean", nullable: false),
                    deletedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    deletedby = table.Column<string>(type: "citext", nullable: true),
                    rowversion = table.Column<byte[]>(type: "bytea", nullable: false),
                    tenantid = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_assetrequests", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "assets",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tag = table.Column<string>(type: "citext", maxLength: 50, nullable: false),
                    name = table.Column<string>(type: "citext", nullable: false),
                    categoryid = table.Column<Guid>(type: "uuid", nullable: false),
                    serialnumber = table.Column<string>(type: "citext", nullable: true),
                    manufacturer = table.Column<string>(type: "citext", nullable: true),
                    model = table.Column<string>(type: "citext", nullable: true),
                    vendor = table.Column<string>(type: "citext", nullable: true),
                    invoicenumber = table.Column<string>(type: "citext", nullable: true),
                    purchasedate = table.Column<DateOnly>(type: "date", nullable: true),
                    purchasecost = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: true),
                    currency = table.Column<string>(type: "citext", nullable: true),
                    warrantyexpiry = table.Column<DateOnly>(type: "date", nullable: true),
                    nextmaintenancedue = table.Column<DateOnly>(type: "date", nullable: true),
                    status = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    condition = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    legalentityid = table.Column<Guid>(type: "uuid", nullable: true),
                    branchid = table.Column<Guid>(type: "uuid", nullable: true),
                    currentemployeeid = table.Column<Guid>(type: "uuid", nullable: true),
                    attributesjson = table.Column<string>(type: "citext", nullable: false),
                    photofileid = table.Column<Guid>(type: "uuid", nullable: true),
                    disposedon = table.Column<DateOnly>(type: "date", nullable: true),
                    disposalmethod = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    disposalvalue = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: true),
                    createdat = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    createdby = table.Column<string>(type: "citext", nullable: true),
                    modifiedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    modifiedby = table.Column<string>(type: "citext", nullable: true),
                    isdeleted = table.Column<bool>(type: "boolean", nullable: false),
                    deletedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    deletedby = table.Column<string>(type: "citext", nullable: true),
                    rowversion = table.Column<byte[]>(type: "bytea", nullable: false),
                    tenantid = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_assets", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "attendancerecords",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    employeeid = table.Column<Guid>(type: "uuid", nullable: false),
                    workdate = table.Column<DateOnly>(type: "date", nullable: false),
                    shiftid = table.Column<Guid>(type: "uuid", nullable: true),
                    firstinutc = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    lastoututc = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    workedminutes = table.Column<int>(type: "integer", nullable: false),
                    lateminutes = table.Column<int>(type: "integer", nullable: false),
                    earlyoutminutes = table.Column<int>(type: "integer", nullable: false),
                    overtimeminutes = table.Column<int>(type: "integer", nullable: false),
                    approvedovertimeminutes = table.Column<int>(type: "integer", nullable: false),
                    status = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    isregularized = table.Column<bool>(type: "boolean", nullable: false),
                    islocked = table.Column<bool>(type: "boolean", nullable: false),
                    hasgeofenceviolation = table.Column<bool>(type: "boolean", nullable: false),
                    remarks = table.Column<string>(type: "citext", nullable: true),
                    createdat = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    createdby = table.Column<string>(type: "citext", nullable: true),
                    modifiedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    modifiedby = table.Column<string>(type: "citext", nullable: true),
                    isdeleted = table.Column<bool>(type: "boolean", nullable: false),
                    deletedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    deletedby = table.Column<string>(type: "citext", nullable: true),
                    rowversion = table.Column<byte[]>(type: "bytea", nullable: false),
                    tenantid = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_attendancerecords", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "auditlogs",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenantid = table.Column<Guid>(type: "uuid", nullable: true),
                    entitytype = table.Column<string>(type: "citext", maxLength: 100, nullable: false),
                    entityid = table.Column<string>(type: "citext", maxLength: 64, nullable: false),
                    action = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    oldvaluesjson = table.Column<string>(type: "citext", nullable: true),
                    newvaluesjson = table.Column<string>(type: "citext", nullable: true),
                    changedcolumns = table.Column<string>(type: "text", nullable: false),
                    userid = table.Column<Guid>(type: "uuid", nullable: true),
                    username = table.Column<string>(type: "citext", nullable: true),
                    ipaddress = table.Column<string>(type: "citext", nullable: true),
                    correlationid = table.Column<string>(type: "citext", nullable: true),
                    at = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    createdat = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    createdby = table.Column<string>(type: "citext", nullable: true),
                    modifiedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    modifiedby = table.Column<string>(type: "citext", nullable: true),
                    isdeleted = table.Column<bool>(type: "boolean", nullable: false),
                    deletedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    deletedby = table.Column<string>(type: "citext", nullable: true),
                    rowversion = table.Column<byte[]>(type: "bytea", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_auditlogs", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "biometricdevices",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    serialnumber = table.Column<string>(type: "citext", nullable: false),
                    name = table.Column<string>(type: "citext", nullable: false),
                    branchid = table.Column<Guid>(type: "uuid", nullable: true),
                    timezone = table.Column<string>(type: "citext", nullable: false),
                    lastsyncat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    isactive = table.Column<bool>(type: "boolean", nullable: false),
                    createdat = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    createdby = table.Column<string>(type: "citext", nullable: true),
                    modifiedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    modifiedby = table.Column<string>(type: "citext", nullable: true),
                    isdeleted = table.Column<bool>(type: "boolean", nullable: false),
                    deletedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    deletedby = table.Column<string>(type: "citext", nullable: true),
                    rowversion = table.Column<byte[]>(type: "bytea", nullable: false),
                    tenantid = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_biometricdevices", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "branches",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    legalentityid = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "citext", nullable: false),
                    name = table.Column<string>(type: "citext", nullable: false),
                    address = table.Column<string>(type: "text", nullable: true),
                    timezone = table.Column<string>(type: "citext", nullable: false),
                    geofence = table.Column<string>(type: "text", nullable: true),
                    holidaycalendarid = table.Column<Guid>(type: "uuid", nullable: true),
                    isactive = table.Column<bool>(type: "boolean", nullable: false),
                    createdat = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    createdby = table.Column<string>(type: "citext", nullable: true),
                    modifiedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    modifiedby = table.Column<string>(type: "citext", nullable: true),
                    isdeleted = table.Column<bool>(type: "boolean", nullable: false),
                    deletedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    deletedby = table.Column<string>(type: "citext", nullable: true),
                    rowversion = table.Column<byte[]>(type: "bytea", nullable: false),
                    tenantid = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_branches", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "businessruledefinitions",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "citext", nullable: false),
                    name = table.Column<string>(type: "citext", nullable: false),
                    category = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    expression = table.Column<string>(type: "citext", nullable: false),
                    resultexpression = table.Column<string>(type: "citext", nullable: true),
                    description = table.Column<string>(type: "citext", nullable: true),
                    priority = table.Column<int>(type: "integer", nullable: false),
                    isactive = table.Column<bool>(type: "boolean", nullable: false),
                    createdat = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    createdby = table.Column<string>(type: "citext", nullable: true),
                    modifiedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    modifiedby = table.Column<string>(type: "citext", nullable: true),
                    isdeleted = table.Column<bool>(type: "boolean", nullable: false),
                    deletedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    deletedby = table.Column<string>(type: "citext", nullable: true),
                    rowversion = table.Column<byte[]>(type: "bytea", nullable: false),
                    tenantid = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_businessruledefinitions", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "consentrecords",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    userid = table.Column<Guid>(type: "uuid", nullable: false),
                    purpose = table.Column<string>(type: "citext", nullable: false),
                    policyversion = table.Column<string>(type: "citext", nullable: false),
                    grantedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    withdrawnat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    ipaddress = table.Column<string>(type: "citext", nullable: true),
                    createdat = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    createdby = table.Column<string>(type: "citext", nullable: true),
                    modifiedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    modifiedby = table.Column<string>(type: "citext", nullable: true),
                    isdeleted = table.Column<bool>(type: "boolean", nullable: false),
                    deletedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    deletedby = table.Column<string>(type: "citext", nullable: true),
                    rowversion = table.Column<byte[]>(type: "bytea", nullable: false),
                    tenantid = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_consentrecords", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "costcenters",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "citext", nullable: false),
                    name = table.Column<string>(type: "citext", nullable: false),
                    legalentityid = table.Column<Guid>(type: "uuid", nullable: true),
                    glaccount = table.Column<string>(type: "citext", nullable: true),
                    isactive = table.Column<bool>(type: "boolean", nullable: false),
                    createdat = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    createdby = table.Column<string>(type: "citext", nullable: true),
                    modifiedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    modifiedby = table.Column<string>(type: "citext", nullable: true),
                    isdeleted = table.Column<bool>(type: "boolean", nullable: false),
                    deletedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    deletedby = table.Column<string>(type: "citext", nullable: true),
                    rowversion = table.Column<byte[]>(type: "bytea", nullable: false),
                    tenantid = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_costcenters", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "countries",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "citext", maxLength: 2, nullable: false),
                    name = table.Column<string>(type: "text", nullable: false),
                    currencycode = table.Column<string>(type: "citext", nullable: false),
                    defaultculture = table.Column<string>(type: "citext", nullable: false),
                    defaulttimezone = table.Column<string>(type: "citext", nullable: false),
                    dateformat = table.Column<string>(type: "citext", nullable: false),
                    phonecode = table.Column<string>(type: "citext", nullable: false),
                    weekenddays = table.Column<string>(type: "text", nullable: false),
                    iddocumenttypes = table.Column<string>(type: "text", nullable: false),
                    addressformat = table.Column<string>(type: "text", nullable: false),
                    payrollrulecode = table.Column<string>(type: "citext", nullable: true),
                    statutoryrulesjson = table.Column<string>(type: "citext", nullable: false),
                    isactive = table.Column<bool>(type: "boolean", nullable: false),
                    createdat = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    createdby = table.Column<string>(type: "citext", nullable: true),
                    modifiedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    modifiedby = table.Column<string>(type: "citext", nullable: true),
                    isdeleted = table.Column<bool>(type: "boolean", nullable: false),
                    deletedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    deletedby = table.Column<string>(type: "citext", nullable: true),
                    rowversion = table.Column<byte[]>(type: "bytea", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_countries", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "customfielddefinitions",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    entitytype = table.Column<string>(type: "citext", nullable: false),
                    key = table.Column<string>(type: "citext", nullable: false),
                    label = table.Column<string>(type: "text", nullable: false),
                    fieldtype = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    section = table.Column<string>(type: "citext", nullable: true),
                    isrequired = table.Column<bool>(type: "boolean", nullable: false),
                    issensitive = table.Column<bool>(type: "boolean", nullable: false),
                    order = table.Column<int>(type: "integer", nullable: false),
                    lookuptypecode = table.Column<string>(type: "citext", nullable: true),
                    options = table.Column<string>(type: "text", nullable: false),
                    validationregex = table.Column<string>(type: "citext", nullable: true),
                    countrycodes = table.Column<string>(type: "text", nullable: false),
                    isactive = table.Column<bool>(type: "boolean", nullable: false),
                    createdat = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    createdby = table.Column<string>(type: "citext", nullable: true),
                    modifiedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    modifiedby = table.Column<string>(type: "citext", nullable: true),
                    isdeleted = table.Column<bool>(type: "boolean", nullable: false),
                    deletedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    deletedby = table.Column<string>(type: "citext", nullable: true),
                    rowversion = table.Column<byte[]>(type: "bytea", nullable: false),
                    tenantid = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_customfielddefinitions", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "dashboards",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "citext", maxLength: 100, nullable: false),
                    name = table.Column<string>(type: "text", nullable: false),
                    owneruserid = table.Column<Guid>(type: "uuid", nullable: true),
                    ispublished = table.Column<bool>(type: "boolean", nullable: false),
                    audience = table.Column<string>(type: "text", nullable: false),
                    priority = table.Column<int>(type: "integer", nullable: false),
                    globalfiltersjson = table.Column<string>(type: "citext", nullable: false),
                    createdat = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    createdby = table.Column<string>(type: "citext", nullable: true),
                    modifiedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    modifiedby = table.Column<string>(type: "citext", nullable: true),
                    isdeleted = table.Column<bool>(type: "boolean", nullable: false),
                    deletedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    deletedby = table.Column<string>(type: "citext", nullable: true),
                    rowversion = table.Column<byte[]>(type: "bytea", nullable: false),
                    tenantid = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_dashboards", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "datasubjectrequests",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    employeeid = table.Column<Guid>(type: "uuid", nullable: false),
                    type = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    requeststatus = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    notes = table.Column<string>(type: "citext", nullable: true),
                    resultfileid = table.Column<Guid>(type: "uuid", nullable: true),
                    requestedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    completedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    dueat = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    createdat = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    createdby = table.Column<string>(type: "citext", nullable: true),
                    modifiedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    modifiedby = table.Column<string>(type: "citext", nullable: true),
                    isdeleted = table.Column<bool>(type: "boolean", nullable: false),
                    deletedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    deletedby = table.Column<string>(type: "citext", nullable: true),
                    rowversion = table.Column<byte[]>(type: "bytea", nullable: false),
                    tenantid = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_datasubjectrequests", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "departments",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    legalentityid = table.Column<Guid>(type: "uuid", nullable: false),
                    branchid = table.Column<Guid>(type: "uuid", nullable: true),
                    parentid = table.Column<Guid>(type: "uuid", nullable: true),
                    code = table.Column<string>(type: "citext", nullable: false),
                    name = table.Column<string>(type: "citext", nullable: false),
                    heademployeeid = table.Column<Guid>(type: "uuid", nullable: true),
                    costcenterid = table.Column<Guid>(type: "uuid", nullable: true),
                    isactive = table.Column<bool>(type: "boolean", nullable: false),
                    createdat = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    createdby = table.Column<string>(type: "citext", nullable: true),
                    modifiedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    modifiedby = table.Column<string>(type: "citext", nullable: true),
                    isdeleted = table.Column<bool>(type: "boolean", nullable: false),
                    deletedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    deletedby = table.Column<string>(type: "citext", nullable: true),
                    rowversion = table.Column<byte[]>(type: "bytea", nullable: false),
                    tenantid = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_departments", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "documenttemplates",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "citext", nullable: false),
                    name = table.Column<string>(type: "text", nullable: false),
                    category = table.Column<string>(type: "citext", nullable: false),
                    language = table.Column<string>(type: "citext", nullable: false),
                    bodyhtml = table.Column<string>(type: "citext", nullable: false),
                    mergefields = table.Column<string>(type: "text", nullable: false),
                    requiresapproval = table.Column<bool>(type: "boolean", nullable: false),
                    requiressignature = table.Column<bool>(type: "boolean", nullable: false),
                    availableiness = table.Column<bool>(type: "boolean", nullable: false),
                    isactive = table.Column<bool>(type: "boolean", nullable: false),
                    createdat = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    createdby = table.Column<string>(type: "citext", nullable: true),
                    modifiedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    modifiedby = table.Column<string>(type: "citext", nullable: true),
                    isdeleted = table.Column<bool>(type: "boolean", nullable: false),
                    deletedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    deletedby = table.Column<string>(type: "citext", nullable: true),
                    rowversion = table.Column<byte[]>(type: "bytea", nullable: false),
                    tenantid = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_documenttemplates", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "employeechangerequests",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    employeeid = table.Column<Guid>(type: "uuid", nullable: false),
                    changetype = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    payloadjson = table.Column<string>(type: "citext", nullable: false),
                    effectivedate = table.Column<DateOnly>(type: "date", nullable: false),
                    comment = table.Column<string>(type: "citext", nullable: true),
                    status = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    workflowinstanceid = table.Column<Guid>(type: "uuid", nullable: true),
                    appliedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    createdat = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    createdby = table.Column<string>(type: "citext", nullable: true),
                    modifiedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    modifiedby = table.Column<string>(type: "citext", nullable: true),
                    isdeleted = table.Column<bool>(type: "boolean", nullable: false),
                    deletedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    deletedby = table.Column<string>(type: "citext", nullable: true),
                    rowversion = table.Column<byte[]>(type: "bytea", nullable: false),
                    tenantid = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_employeechangerequests", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "employees",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    employeenumber = table.Column<string>(type: "citext", maxLength: 50, nullable: false),
                    displayname = table.Column<string>(type: "citext", maxLength: 300, nullable: false),
                    workemail = table.Column<string>(type: "citext", maxLength: 256, nullable: false),
                    personalemail = table.Column<string>(type: "citext", nullable: true),
                    mobilephone = table.Column<string>(type: "citext", nullable: true),
                    dateofbirth = table.Column<DateOnly>(type: "date", nullable: true),
                    gender = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    maritalstatus = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    nationality = table.Column<string>(type: "citext", nullable: true),
                    religion = table.Column<string>(type: "citext", nullable: true),
                    homeaddress = table.Column<string>(type: "text", nullable: true),
                    emergencycontactname = table.Column<string>(type: "citext", nullable: true),
                    emergencycontactphone = table.Column<string>(type: "citext", nullable: true),
                    photourl = table.Column<string>(type: "citext", nullable: true),
                    status = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    employmenttype = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    hiredate = table.Column<DateOnly>(type: "date", nullable: false),
                    probationenddate = table.Column<DateOnly>(type: "date", nullable: true),
                    confirmationdate = table.Column<DateOnly>(type: "date", nullable: true),
                    noticedate = table.Column<DateOnly>(type: "date", nullable: true),
                    lastworkingdate = table.Column<DateOnly>(type: "date", nullable: true),
                    terminationtype = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    terminationreason = table.Column<string>(type: "citext", nullable: true),
                    isfinalsettlementdone = table.Column<bool>(type: "boolean", nullable: false),
                    nationalidnumber = table.Column<string>(type: "citext", nullable: true),
                    taxidnumber = table.Column<string>(type: "citext", nullable: true),
                    socialsecuritynumber = table.Column<string>(type: "citext", nullable: true),
                    customfieldsjson = table.Column<string>(type: "citext", nullable: false),
                    userid = table.Column<Guid>(type: "uuid", nullable: true),
                    legalentityid = table.Column<Guid>(type: "uuid", nullable: false),
                    branchid = table.Column<Guid>(type: "uuid", nullable: true),
                    departmentid = table.Column<Guid>(type: "uuid", nullable: false),
                    teamid = table.Column<Guid>(type: "uuid", nullable: true),
                    positionid = table.Column<Guid>(type: "uuid", nullable: true),
                    gradeid = table.Column<Guid>(type: "uuid", nullable: true),
                    managerid = table.Column<Guid>(type: "uuid", nullable: true),
                    costcenterid = table.Column<Guid>(type: "uuid", nullable: true),
                    jobtitle = table.Column<string>(type: "citext", maxLength: 200, nullable: false),
                    countrycode = table.Column<string>(type: "citext", maxLength: 2, nullable: false),
                    FirstName = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    LastName = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    MiddleName = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    NativeFullName = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    createdat = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    createdby = table.Column<string>(type: "citext", nullable: true),
                    modifiedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    modifiedby = table.Column<string>(type: "citext", nullable: true),
                    isdeleted = table.Column<bool>(type: "boolean", nullable: false),
                    deletedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    deletedby = table.Column<string>(type: "citext", nullable: true),
                    rowversion = table.Column<byte[]>(type: "bytea", nullable: false),
                    tenantid = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_employees", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "exchangerates",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    fromcurrency = table.Column<string>(type: "citext", maxLength: 3, nullable: false),
                    tocurrency = table.Column<string>(type: "citext", maxLength: 3, nullable: false),
                    rate = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    effectivedate = table.Column<DateOnly>(type: "date", nullable: false),
                    createdat = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    createdby = table.Column<string>(type: "citext", nullable: true),
                    modifiedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    modifiedby = table.Column<string>(type: "citext", nullable: true),
                    isdeleted = table.Column<bool>(type: "boolean", nullable: false),
                    deletedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    deletedby = table.Column<string>(type: "citext", nullable: true),
                    rowversion = table.Column<byte[]>(type: "bytea", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_exchangerates", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "exportjobs",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    requestedbyuserid = table.Column<Guid>(type: "uuid", nullable: false),
                    reportcode = table.Column<string>(type: "citext", nullable: false),
                    format = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    parametersjson = table.Column<string>(type: "citext", nullable: false),
                    status = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    resultfileid = table.Column<Guid>(type: "uuid", nullable: true),
                    rowcount = table.Column<int>(type: "integer", nullable: true),
                    error = table.Column<string>(type: "citext", nullable: true),
                    completedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    createdat = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    createdby = table.Column<string>(type: "citext", nullable: true),
                    modifiedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    modifiedby = table.Column<string>(type: "citext", nullable: true),
                    isdeleted = table.Column<bool>(type: "boolean", nullable: false),
                    deletedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    deletedby = table.Column<string>(type: "citext", nullable: true),
                    rowversion = table.Column<byte[]>(type: "bytea", nullable: false),
                    tenantid = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_exportjobs", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "formlayouts",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    entitytype = table.Column<string>(type: "citext", nullable: false),
                    countrycode = table.Column<string>(type: "citext", nullable: true),
                    role = table.Column<string>(type: "citext", nullable: true),
                    schemajson = table.Column<string>(type: "citext", nullable: false),
                    version = table.Column<int>(type: "integer", nullable: false),
                    isactive = table.Column<bool>(type: "boolean", nullable: false),
                    createdat = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    createdby = table.Column<string>(type: "citext", nullable: true),
                    modifiedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    modifiedby = table.Column<string>(type: "citext", nullable: true),
                    isdeleted = table.Column<bool>(type: "boolean", nullable: false),
                    deletedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    deletedby = table.Column<string>(type: "citext", nullable: true),
                    rowversion = table.Column<byte[]>(type: "bytea", nullable: false),
                    tenantid = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_formlayouts", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "grades",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "citext", nullable: false),
                    name = table.Column<string>(type: "citext", nullable: false),
                    level = table.Column<int>(type: "integer", nullable: false),
                    minsalary = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: true),
                    maxsalary = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: true),
                    currency = table.Column<string>(type: "citext", nullable: true),
                    isactive = table.Column<bool>(type: "boolean", nullable: false),
                    createdat = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    createdby = table.Column<string>(type: "citext", nullable: true),
                    modifiedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    modifiedby = table.Column<string>(type: "citext", nullable: true),
                    isdeleted = table.Column<bool>(type: "boolean", nullable: false),
                    deletedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    deletedby = table.Column<string>(type: "citext", nullable: true),
                    rowversion = table.Column<byte[]>(type: "bytea", nullable: false),
                    tenantid = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_grades", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "holidaycalendars",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "citext", nullable: false),
                    countrycode = table.Column<string>(type: "citext", nullable: false),
                    isdefaultforcountry = table.Column<bool>(type: "boolean", nullable: false),
                    createdat = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    createdby = table.Column<string>(type: "citext", nullable: true),
                    modifiedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    modifiedby = table.Column<string>(type: "citext", nullable: true),
                    isdeleted = table.Column<bool>(type: "boolean", nullable: false),
                    deletedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    deletedby = table.Column<string>(type: "citext", nullable: true),
                    rowversion = table.Column<byte[]>(type: "bytea", nullable: false),
                    tenantid = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_holidaycalendars", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "idempotencyrecords",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenantid = table.Column<Guid>(type: "uuid", nullable: true),
                    key = table.Column<string>(type: "citext", maxLength: 200, nullable: false),
                    requesthash = table.Column<string>(type: "citext", nullable: false),
                    statuscode = table.Column<int>(type: "integer", nullable: false),
                    responsebody = table.Column<string>(type: "citext", nullable: true),
                    contenttype = table.Column<string>(type: "citext", nullable: true),
                    expiresat = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    createdat = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    createdby = table.Column<string>(type: "citext", nullable: true),
                    modifiedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    modifiedby = table.Column<string>(type: "citext", nullable: true),
                    isdeleted = table.Column<bool>(type: "boolean", nullable: false),
                    deletedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    deletedby = table.Column<string>(type: "citext", nullable: true),
                    rowversion = table.Column<byte[]>(type: "bytea", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_idempotencyrecords", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "importjobs",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    entitytype = table.Column<string>(type: "citext", nullable: false),
                    fileid = table.Column<Guid>(type: "uuid", nullable: false),
                    requestedbyuserid = table.Column<Guid>(type: "uuid", nullable: false),
                    status = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    totalrows = table.Column<int>(type: "integer", nullable: false),
                    succeededrows = table.Column<int>(type: "integer", nullable: false),
                    failedrows = table.Column<int>(type: "integer", nullable: false),
                    errorsjson = table.Column<string>(type: "citext", nullable: false),
                    dryrun = table.Column<bool>(type: "boolean", nullable: false),
                    createdat = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    createdby = table.Column<string>(type: "citext", nullable: true),
                    modifiedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    modifiedby = table.Column<string>(type: "citext", nullable: true),
                    isdeleted = table.Column<bool>(type: "boolean", nullable: false),
                    deletedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    deletedby = table.Column<string>(type: "citext", nullable: true),
                    rowversion = table.Column<byte[]>(type: "bytea", nullable: false),
                    tenantid = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_importjobs", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "invoices",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    number = table.Column<string>(type: "citext", maxLength: 30, nullable: false),
                    subscriptionid = table.Column<Guid>(type: "uuid", nullable: false),
                    currency = table.Column<string>(type: "citext", nullable: false),
                    status = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    issuedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    dueat = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    paidat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    taxrate = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    subtotal = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    taxamount = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    total = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    externalpaymentid = table.Column<string>(type: "citext", nullable: true),
                    createdat = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    createdby = table.Column<string>(type: "citext", nullable: true),
                    modifiedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    modifiedby = table.Column<string>(type: "citext", nullable: true),
                    isdeleted = table.Column<bool>(type: "boolean", nullable: false),
                    deletedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    deletedby = table.Column<string>(type: "citext", nullable: true),
                    rowversion = table.Column<byte[]>(type: "bytea", nullable: false),
                    tenantid = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_invoices", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "leaveledgerentries",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    employeeid = table.Column<Guid>(type: "uuid", nullable: false),
                    leavetypeid = table.Column<Guid>(type: "uuid", nullable: false),
                    year = table.Column<int>(type: "integer", nullable: false),
                    entrydate = table.Column<DateOnly>(type: "date", nullable: false),
                    entrytype = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    amount = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    referenceid = table.Column<Guid>(type: "uuid", nullable: true),
                    expireson = table.Column<DateOnly>(type: "date", nullable: true),
                    notes = table.Column<string>(type: "citext", nullable: true),
                    createdat = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    createdby = table.Column<string>(type: "citext", nullable: true),
                    modifiedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    modifiedby = table.Column<string>(type: "citext", nullable: true),
                    isdeleted = table.Column<bool>(type: "boolean", nullable: false),
                    deletedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    deletedby = table.Column<string>(type: "citext", nullable: true),
                    rowversion = table.Column<byte[]>(type: "bytea", nullable: false),
                    tenantid = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_leaveledgerentries", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "leavepolicies",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    leavetypeid = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "citext", nullable: false),
                    legalentityid = table.Column<Guid>(type: "uuid", nullable: true),
                    gradeid = table.Column<Guid>(type: "uuid", nullable: true),
                    employmenttype = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    accrualfrequency = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    annualentitlement = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    servicetiers = table.Column<string>(type: "text", nullable: false),
                    prorataonjoin = table.Column<bool>(type: "boolean", nullable: false),
                    prorataonexit = table.Column<bool>(type: "boolean", nullable: false),
                    minservicemonthstoavail = table.Column<int>(type: "integer", nullable: false),
                    maxcarryforward = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    carryforwardexpirymonths = table.Column<int>(type: "integer", nullable: false),
                    maxbalancecap = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: true),
                    encashmentallowed = table.Column<bool>(type: "boolean", nullable: false),
                    maxencashmentdaysperyear = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    encashonexit = table.Column<bool>(type: "boolean", nullable: false),
                    roundingstep = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    effectivefrom = table.Column<DateOnly>(type: "date", nullable: false),
                    effectiveto = table.Column<DateOnly>(type: "date", nullable: true),
                    createdat = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    createdby = table.Column<string>(type: "citext", nullable: true),
                    modifiedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    modifiedby = table.Column<string>(type: "citext", nullable: true),
                    isdeleted = table.Column<bool>(type: "boolean", nullable: false),
                    deletedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    deletedby = table.Column<string>(type: "citext", nullable: true),
                    rowversion = table.Column<byte[]>(type: "bytea", nullable: false),
                    tenantid = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_leavepolicies", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "leaverequests",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    employeeid = table.Column<Guid>(type: "uuid", nullable: false),
                    leavetypeid = table.Column<Guid>(type: "uuid", nullable: false),
                    startdate = table.Column<DateOnly>(type: "date", nullable: false),
                    enddate = table.Column<DateOnly>(type: "date", nullable: false),
                    startsession = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    endsession = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    days = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    reason = table.Column<string>(type: "citext", nullable: true),
                    contactduringleave = table.Column<string>(type: "citext", nullable: true),
                    attachmentfileid = table.Column<Guid>(type: "uuid", nullable: true),
                    handoveremployeeid = table.Column<Guid>(type: "uuid", nullable: true),
                    status = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    workflowinstanceid = table.Column<Guid>(type: "uuid", nullable: true),
                    submittedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    decidedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    cancellationreason = table.Column<string>(type: "citext", nullable: true),
                    createdat = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    createdby = table.Column<string>(type: "citext", nullable: true),
                    modifiedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    modifiedby = table.Column<string>(type: "citext", nullable: true),
                    isdeleted = table.Column<bool>(type: "boolean", nullable: false),
                    deletedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    deletedby = table.Column<string>(type: "citext", nullable: true),
                    rowversion = table.Column<byte[]>(type: "bytea", nullable: false),
                    tenantid = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_leaverequests", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "leavetypes",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "citext", maxLength: 50, nullable: false),
                    name = table.Column<string>(type: "text", nullable: false),
                    color = table.Column<string>(type: "citext", nullable: false),
                    ispaid = table.Column<bool>(type: "boolean", nullable: false),
                    unit = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    countrycode = table.Column<string>(type: "citext", nullable: true),
                    legalentityid = table.Column<Guid>(type: "uuid", nullable: true),
                    genderrestriction = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    allowhalfday = table.Column<bool>(type: "boolean", nullable: false),
                    allownegativebalance = table.Column<bool>(type: "boolean", nullable: false),
                    maxnegativebalance = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    maxconsecutivedays = table.Column<int>(type: "integer", nullable: true),
                    minnoticedays = table.Column<int>(type: "integer", nullable: false),
                    requireattachmentafterdays = table.Column<int>(type: "integer", nullable: true),
                    countweekends = table.Column<bool>(type: "boolean", nullable: false),
                    countholidays = table.Column<bool>(type: "boolean", nullable: false),
                    allowoverlapwithteam = table.Column<bool>(type: "boolean", nullable: false),
                    maxteamabsencepercent = table.Column<int>(type: "integer", nullable: true),
                    isbalancetracked = table.Column<bool>(type: "boolean", nullable: false),
                    availableduringprobation = table.Column<bool>(type: "boolean", nullable: false),
                    maxtimesperyear = table.Column<int>(type: "integer", nullable: true),
                    eligibilityexpression = table.Column<string>(type: "citext", nullable: true),
                    sortorder = table.Column<int>(type: "integer", nullable: false),
                    isactive = table.Column<bool>(type: "boolean", nullable: false),
                    createdat = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    createdby = table.Column<string>(type: "citext", nullable: true),
                    modifiedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    modifiedby = table.Column<string>(type: "citext", nullable: true),
                    isdeleted = table.Column<bool>(type: "boolean", nullable: false),
                    deletedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    deletedby = table.Column<string>(type: "citext", nullable: true),
                    rowversion = table.Column<byte[]>(type: "bytea", nullable: false),
                    tenantid = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_leavetypes", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "legalentities",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "citext", nullable: false),
                    name = table.Column<string>(type: "citext", nullable: false),
                    countrycode = table.Column<string>(type: "citext", nullable: false),
                    basecurrency = table.Column<string>(type: "citext", nullable: false),
                    registrationnumber = table.Column<string>(type: "citext", nullable: true),
                    taxnumber = table.Column<string>(type: "citext", nullable: true),
                    address = table.Column<string>(type: "text", nullable: true),
                    timezone = table.Column<string>(type: "citext", nullable: false),
                    employerbankid = table.Column<string>(type: "citext", nullable: true),
                    payerbankroutingcode = table.Column<string>(type: "citext", nullable: true),
                    payeriban = table.Column<string>(type: "citext", nullable: true),
                    isactive = table.Column<bool>(type: "boolean", nullable: false),
                    createdat = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    createdby = table.Column<string>(type: "citext", nullable: true),
                    modifiedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    modifiedby = table.Column<string>(type: "citext", nullable: true),
                    isdeleted = table.Column<bool>(type: "boolean", nullable: false),
                    deletedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    deletedby = table.Column<string>(type: "citext", nullable: true),
                    rowversion = table.Column<byte[]>(type: "bytea", nullable: false),
                    tenantid = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_legalentities", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "letterrequests",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    employeeid = table.Column<Guid>(type: "uuid", nullable: false),
                    templateid = table.Column<Guid>(type: "uuid", nullable: false),
                    purpose = table.Column<string>(type: "citext", nullable: false),
                    addressee = table.Column<string>(type: "citext", nullable: true),
                    language = table.Column<string>(type: "citext", nullable: false),
                    status = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    workflowinstanceid = table.Column<Guid>(type: "uuid", nullable: true),
                    generatedfileid = table.Column<Guid>(type: "uuid", nullable: true),
                    generatedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    createdat = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    createdby = table.Column<string>(type: "citext", nullable: true),
                    modifiedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    modifiedby = table.Column<string>(type: "citext", nullable: true),
                    isdeleted = table.Column<bool>(type: "boolean", nullable: false),
                    deletedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    deletedby = table.Column<string>(type: "citext", nullable: true),
                    rowversion = table.Column<byte[]>(type: "bytea", nullable: false),
                    tenantid = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_letterrequests", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "listviews",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    entitytype = table.Column<string>(type: "citext", nullable: false),
                    name = table.Column<string>(type: "citext", nullable: false),
                    owneruserid = table.Column<Guid>(type: "uuid", nullable: true),
                    columnsjson = table.Column<string>(type: "citext", nullable: false),
                    filtersjson = table.Column<string>(type: "citext", nullable: false),
                    sortjson = table.Column<string>(type: "citext", nullable: true),
                    isdefault = table.Column<bool>(type: "boolean", nullable: false),
                    createdat = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    createdby = table.Column<string>(type: "citext", nullable: true),
                    modifiedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    modifiedby = table.Column<string>(type: "citext", nullable: true),
                    isdeleted = table.Column<bool>(type: "boolean", nullable: false),
                    deletedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    deletedby = table.Column<string>(type: "citext", nullable: true),
                    rowversion = table.Column<byte[]>(type: "bytea", nullable: false),
                    tenantid = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_listviews", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "loans",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    employeeid = table.Column<Guid>(type: "uuid", nullable: false),
                    loantype = table.Column<string>(type: "citext", nullable: false),
                    principal = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    currency = table.Column<string>(type: "citext", nullable: false),
                    installments = table.Column<int>(type: "integer", nullable: false),
                    installmentamount = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    startyear = table.Column<int>(type: "integer", nullable: false),
                    startmonth = table.Column<int>(type: "integer", nullable: false),
                    loanstatus = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    status = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    workflowinstanceid = table.Column<Guid>(type: "uuid", nullable: true),
                    reason = table.Column<string>(type: "citext", nullable: true),
                    createdat = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    createdby = table.Column<string>(type: "citext", nullable: true),
                    modifiedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    modifiedby = table.Column<string>(type: "citext", nullable: true),
                    isdeleted = table.Column<bool>(type: "boolean", nullable: false),
                    deletedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    deletedby = table.Column<string>(type: "citext", nullable: true),
                    rowversion = table.Column<byte[]>(type: "bytea", nullable: false),
                    tenantid = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_loans", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "loginhistory",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenantid = table.Column<Guid>(type: "uuid", nullable: true),
                    userid = table.Column<Guid>(type: "uuid", nullable: true),
                    username = table.Column<string>(type: "citext", nullable: false),
                    at = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    ipaddress = table.Column<string>(type: "citext", nullable: true),
                    useragent = table.Column<string>(type: "citext", nullable: true),
                    succeeded = table.Column<bool>(type: "boolean", nullable: false),
                    failurereason = table.Column<string>(type: "citext", nullable: true),
                    method = table.Column<string>(type: "citext", nullable: false),
                    createdat = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    createdby = table.Column<string>(type: "citext", nullable: true),
                    modifiedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    modifiedby = table.Column<string>(type: "citext", nullable: true),
                    isdeleted = table.Column<bool>(type: "boolean", nullable: false),
                    deletedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    deletedby = table.Column<string>(type: "citext", nullable: true),
                    rowversion = table.Column<byte[]>(type: "bytea", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_loginhistory", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "lookuptypes",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "citext", maxLength: 50, nullable: false),
                    name = table.Column<string>(type: "text", nullable: false),
                    issystem = table.Column<bool>(type: "boolean", nullable: false),
                    createdat = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    createdby = table.Column<string>(type: "citext", nullable: true),
                    modifiedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    modifiedby = table.Column<string>(type: "citext", nullable: true),
                    isdeleted = table.Column<bool>(type: "boolean", nullable: false),
                    deletedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    deletedby = table.Column<string>(type: "citext", nullable: true),
                    rowversion = table.Column<byte[]>(type: "bytea", nullable: false),
                    tenantid = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_lookuptypes", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "menuitems",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    key = table.Column<string>(type: "citext", maxLength: 100, nullable: false),
                    parentkey = table.Column<string>(type: "citext", maxLength: 100, nullable: true),
                    label = table.Column<string>(type: "text", nullable: false),
                    icon = table.Column<string>(type: "citext", nullable: false),
                    accentcolor = table.Column<string>(type: "citext", nullable: true),
                    route = table.Column<string>(type: "citext", nullable: true),
                    order = table.Column<int>(type: "integer", nullable: false),
                    requiredpermission = table.Column<string>(type: "citext", nullable: true),
                    requiredmodule = table.Column<string>(type: "citext", nullable: true),
                    countrycodes = table.Column<string>(type: "text", nullable: false),
                    isvisible = table.Column<bool>(type: "boolean", nullable: false),
                    showinmobiletabbar = table.Column<bool>(type: "boolean", nullable: false),
                    isgroup = table.Column<bool>(type: "boolean", nullable: false),
                    createdat = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    createdby = table.Column<string>(type: "citext", nullable: true),
                    modifiedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    modifiedby = table.Column<string>(type: "citext", nullable: true),
                    isdeleted = table.Column<bool>(type: "boolean", nullable: false),
                    deletedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    deletedby = table.Column<string>(type: "citext", nullable: true),
                    rowversion = table.Column<byte[]>(type: "bytea", nullable: false),
                    tenantid = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_menuitems", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "notifications",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    userid = table.Column<Guid>(type: "uuid", nullable: false),
                    eventcode = table.Column<string>(type: "citext", nullable: false),
                    channel = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    title = table.Column<string>(type: "citext", nullable: false),
                    body = table.Column<string>(type: "citext", nullable: false),
                    link = table.Column<string>(type: "citext", nullable: true),
                    isread = table.Column<bool>(type: "boolean", nullable: false),
                    readat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    delivered = table.Column<bool>(type: "boolean", nullable: false),
                    deliveryerror = table.Column<string>(type: "citext", nullable: true),
                    createdat = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    createdby = table.Column<string>(type: "citext", nullable: true),
                    modifiedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    modifiedby = table.Column<string>(type: "citext", nullable: true),
                    isdeleted = table.Column<bool>(type: "boolean", nullable: false),
                    deletedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    deletedby = table.Column<string>(type: "citext", nullable: true),
                    rowversion = table.Column<byte[]>(type: "bytea", nullable: false),
                    tenantid = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_notifications", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "notificationtemplates",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    eventcode = table.Column<string>(type: "citext", nullable: false),
                    channel = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    language = table.Column<string>(type: "citext", nullable: false),
                    subject = table.Column<string>(type: "citext", nullable: true),
                    body = table.Column<string>(type: "citext", nullable: false),
                    isactive = table.Column<bool>(type: "boolean", nullable: false),
                    createdat = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    createdby = table.Column<string>(type: "citext", nullable: true),
                    modifiedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    modifiedby = table.Column<string>(type: "citext", nullable: true),
                    isdeleted = table.Column<bool>(type: "boolean", nullable: false),
                    deletedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    deletedby = table.Column<string>(type: "citext", nullable: true),
                    rowversion = table.Column<byte[]>(type: "bytea", nullable: false),
                    tenantid = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_notificationtemplates", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "numbersequences",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "citext", maxLength: 50, nullable: false),
                    prefix = table.Column<string>(type: "citext", nullable: false),
                    pattern = table.Column<string>(type: "citext", nullable: false),
                    nextvalue = table.Column<long>(type: "bigint", nullable: false),
                    reset = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    lastresetyear = table.Column<int>(type: "integer", nullable: true),
                    lastresetmonth = table.Column<int>(type: "integer", nullable: true),
                    createdat = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    createdby = table.Column<string>(type: "citext", nullable: true),
                    modifiedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    modifiedby = table.Column<string>(type: "citext", nullable: true),
                    isdeleted = table.Column<bool>(type: "boolean", nullable: false),
                    deletedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    deletedby = table.Column<string>(type: "citext", nullable: true),
                    rowversion = table.Column<byte[]>(type: "bytea", nullable: false),
                    tenantid = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_numbersequences", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "outboxmessages",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenantid = table.Column<Guid>(type: "uuid", nullable: true),
                    type = table.Column<string>(type: "citext", maxLength: 300, nullable: false),
                    content = table.Column<string>(type: "citext", nullable: false),
                    occurredon = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    processedon = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    attempts = table.Column<int>(type: "integer", nullable: false),
                    error = table.Column<string>(type: "citext", nullable: true),
                    createdat = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    createdby = table.Column<string>(type: "citext", nullable: true),
                    modifiedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    modifiedby = table.Column<string>(type: "citext", nullable: true),
                    isdeleted = table.Column<bool>(type: "boolean", nullable: false),
                    deletedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    deletedby = table.Column<string>(type: "citext", nullable: true),
                    rowversion = table.Column<byte[]>(type: "bytea", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_outboxmessages", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "overtimerules",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "citext", nullable: false),
                    legalentityid = table.Column<Guid>(type: "uuid", nullable: true),
                    minimumminutes = table.Column<int>(type: "integer", nullable: false),
                    roundingminutes = table.Column<int>(type: "integer", nullable: false),
                    workdaymultiplier = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    weekendmultiplier = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    holidaymultiplier = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    nightmultiplier = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    maxdailyminutes = table.Column<int>(type: "integer", nullable: false),
                    maxmonthlyminutes = table.Column<int>(type: "integer", nullable: false),
                    requiresapproval = table.Column<bool>(type: "boolean", nullable: false),
                    expression = table.Column<string>(type: "citext", nullable: true),
                    isactive = table.Column<bool>(type: "boolean", nullable: false),
                    createdat = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    createdby = table.Column<string>(type: "citext", nullable: true),
                    modifiedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    modifiedby = table.Column<string>(type: "citext", nullable: true),
                    isdeleted = table.Column<bool>(type: "boolean", nullable: false),
                    deletedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    deletedby = table.Column<string>(type: "citext", nullable: true),
                    rowversion = table.Column<byte[]>(type: "bytea", nullable: false),
                    tenantid = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_overtimerules", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "paycomponents",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "citext", maxLength: 50, nullable: false),
                    name = table.Column<string>(type: "text", nullable: false),
                    type = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    method = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    formula = table.Column<string>(type: "citext", nullable: true),
                    basecomponentcode = table.Column<string>(type: "citext", nullable: true),
                    percentage = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: true),
                    istaxable = table.Column<bool>(type: "boolean", nullable: false),
                    isrecurring = table.Column<bool>(type: "boolean", nullable: false),
                    isprorated = table.Column<bool>(type: "boolean", nullable: false),
                    countsforgratuity = table.Column<bool>(type: "boolean", nullable: false),
                    countsforsocialsecurity = table.Column<bool>(type: "boolean", nullable: false),
                    showonpayslip = table.Column<bool>(type: "boolean", nullable: false),
                    paysliporder = table.Column<int>(type: "integer", nullable: false),
                    calculationorder = table.Column<int>(type: "integer", nullable: false),
                    rounding = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    roundingdecimals = table.Column<int>(type: "integer", nullable: false),
                    glaccount = table.Column<string>(type: "citext", nullable: true),
                    countrycode = table.Column<string>(type: "citext", maxLength: 2, nullable: true),
                    issystem = table.Column<bool>(type: "boolean", nullable: false),
                    isactive = table.Column<bool>(type: "boolean", nullable: false),
                    createdat = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    createdby = table.Column<string>(type: "citext", nullable: true),
                    modifiedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    modifiedby = table.Column<string>(type: "citext", nullable: true),
                    isdeleted = table.Column<bool>(type: "boolean", nullable: false),
                    deletedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    deletedby = table.Column<string>(type: "citext", nullable: true),
                    rowversion = table.Column<byte[]>(type: "bytea", nullable: false),
                    tenantid = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_paycomponents", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "payrolladjustments",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    employeeid = table.Column<Guid>(type: "uuid", nullable: false),
                    year = table.Column<int>(type: "integer", nullable: false),
                    month = table.Column<int>(type: "integer", nullable: false),
                    componentcode = table.Column<string>(type: "citext", nullable: false),
                    amount = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    isretro = table.Column<bool>(type: "boolean", nullable: false),
                    retrofrom = table.Column<DateOnly>(type: "date", nullable: true),
                    retroto = table.Column<DateOnly>(type: "date", nullable: true),
                    reason = table.Column<string>(type: "citext", nullable: false),
                    processedinrunid = table.Column<Guid>(type: "uuid", nullable: true),
                    createdat = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    createdby = table.Column<string>(type: "citext", nullable: true),
                    modifiedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    modifiedby = table.Column<string>(type: "citext", nullable: true),
                    isdeleted = table.Column<bool>(type: "boolean", nullable: false),
                    deletedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    deletedby = table.Column<string>(type: "citext", nullable: true),
                    rowversion = table.Column<byte[]>(type: "bytea", nullable: false),
                    tenantid = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_payrolladjustments", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "payrollruns",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    legalentityid = table.Column<Guid>(type: "uuid", nullable: false),
                    year = table.Column<int>(type: "integer", nullable: false),
                    month = table.Column<int>(type: "integer", nullable: false),
                    runtype = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    periodstart = table.Column<DateOnly>(type: "date", nullable: false),
                    periodend = table.Column<DateOnly>(type: "date", nullable: false),
                    paydate = table.Column<DateOnly>(type: "date", nullable: false),
                    currency = table.Column<string>(type: "citext", maxLength: 3, nullable: false),
                    runstatus = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    status = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    workflowinstanceid = table.Column<Guid>(type: "uuid", nullable: true),
                    calculatedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    approvedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    lockedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    publishedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    employeecount = table.Column<int>(type: "integer", nullable: false),
                    totalgross = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    totaldeductions = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    totalnet = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    totalemployercost = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    notes = table.Column<string>(type: "citext", nullable: true),
                    createdat = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    createdby = table.Column<string>(type: "citext", nullable: true),
                    modifiedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    modifiedby = table.Column<string>(type: "citext", nullable: true),
                    isdeleted = table.Column<bool>(type: "boolean", nullable: false),
                    deletedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    deletedby = table.Column<string>(type: "citext", nullable: true),
                    rowversion = table.Column<byte[]>(type: "bytea", nullable: false),
                    tenantid = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_payrollruns", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "plans",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "citext", maxLength: 50, nullable: false),
                    name = table.Column<string>(type: "citext", nullable: false),
                    tier = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    description = table.Column<string>(type: "citext", nullable: true),
                    maxemployees = table.Column<int>(type: "integer", nullable: false),
                    maxusers = table.Column<int>(type: "integer", nullable: false),
                    storagegb = table.Column<int>(type: "integer", nullable: false),
                    trialdays = table.Column<int>(type: "integer", nullable: false),
                    isactive = table.Column<bool>(type: "boolean", nullable: false),
                    ispublic = table.Column<bool>(type: "boolean", nullable: false),
                    sortorder = table.Column<int>(type: "integer", nullable: false),
                    modules = table.Column<string>(type: "text", nullable: false),
                    features = table.Column<string>(type: "text", nullable: false),
                    createdat = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    createdby = table.Column<string>(type: "citext", nullable: true),
                    modifiedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    modifiedby = table.Column<string>(type: "citext", nullable: true),
                    isdeleted = table.Column<bool>(type: "boolean", nullable: false),
                    deletedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    deletedby = table.Column<string>(type: "citext", nullable: true),
                    rowversion = table.Column<byte[]>(type: "bytea", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_plans", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "positions",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "citext", nullable: false),
                    title = table.Column<string>(type: "text", nullable: false),
                    departmentid = table.Column<Guid>(type: "uuid", nullable: false),
                    gradeid = table.Column<Guid>(type: "uuid", nullable: true),
                    reportstopositionid = table.Column<Guid>(type: "uuid", nullable: true),
                    headcount = table.Column<int>(type: "integer", nullable: false),
                    isactive = table.Column<bool>(type: "boolean", nullable: false),
                    createdat = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    createdby = table.Column<string>(type: "citext", nullable: true),
                    modifiedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    modifiedby = table.Column<string>(type: "citext", nullable: true),
                    isdeleted = table.Column<bool>(type: "boolean", nullable: false),
                    deletedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    deletedby = table.Column<string>(type: "citext", nullable: true),
                    rowversion = table.Column<byte[]>(type: "bytea", nullable: false),
                    tenantid = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_positions", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "pushsubscriptions",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    userid = table.Column<Guid>(type: "uuid", nullable: false),
                    endpoint = table.Column<string>(type: "citext", nullable: false),
                    p256dh = table.Column<string>(type: "citext", nullable: false),
                    auth = table.Column<string>(type: "citext", nullable: false),
                    useragent = table.Column<string>(type: "citext", nullable: true),
                    createdat = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    createdby = table.Column<string>(type: "citext", nullable: true),
                    modifiedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    modifiedby = table.Column<string>(type: "citext", nullable: true),
                    isdeleted = table.Column<bool>(type: "boolean", nullable: false),
                    deletedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    deletedby = table.Column<string>(type: "citext", nullable: true),
                    rowversion = table.Column<byte[]>(type: "bytea", nullable: false),
                    tenantid = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_pushsubscriptions", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "refreshtokens",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    userid = table.Column<Guid>(type: "uuid", nullable: false),
                    tenantid = table.Column<Guid>(type: "uuid", nullable: true),
                    tokenhash = table.Column<string>(type: "citext", maxLength: 100, nullable: false),
                    createdat = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    expiresat = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    createdbyip = table.Column<string>(type: "citext", maxLength: 64, nullable: true),
                    revokedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    replacedbyhash = table.Column<string>(type: "citext", maxLength: 100, nullable: true),
                    familyid = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_refreshtokens", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "regularizationrequests",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    employeeid = table.Column<Guid>(type: "uuid", nullable: false),
                    workdate = table.Column<DateOnly>(type: "date", nullable: false),
                    requestedinutc = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    requestedoututc = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    reason = table.Column<string>(type: "citext", nullable: false),
                    status = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    workflowinstanceid = table.Column<Guid>(type: "uuid", nullable: true),
                    createdat = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    createdby = table.Column<string>(type: "citext", nullable: true),
                    modifiedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    modifiedby = table.Column<string>(type: "citext", nullable: true),
                    isdeleted = table.Column<bool>(type: "boolean", nullable: false),
                    deletedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    deletedby = table.Column<string>(type: "citext", nullable: true),
                    rowversion = table.Column<byte[]>(type: "bytea", nullable: false),
                    tenantid = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_regularizationrequests", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "reportdefinitions",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "citext", maxLength: 100, nullable: false),
                    name = table.Column<string>(type: "text", nullable: false),
                    category = table.Column<string>(type: "citext", nullable: false),
                    datasetcode = table.Column<string>(type: "citext", maxLength: 50, nullable: false),
                    definitionjson = table.Column<string>(type: "citext", nullable: false),
                    visibility = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    owneruserid = table.Column<Guid>(type: "uuid", nullable: true),
                    isstandard = table.Column<bool>(type: "boolean", nullable: false),
                    sharedwithgroups = table.Column<string>(type: "text", nullable: false),
                    description = table.Column<string>(type: "citext", nullable: true),
                    createdat = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    createdby = table.Column<string>(type: "citext", nullable: true),
                    modifiedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    modifiedby = table.Column<string>(type: "citext", nullable: true),
                    isdeleted = table.Column<bool>(type: "boolean", nullable: false),
                    deletedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    deletedby = table.Column<string>(type: "citext", nullable: true),
                    rowversion = table.Column<byte[]>(type: "bytea", nullable: false),
                    tenantid = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_reportdefinitions", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "reportsubscriptions",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    reportid = table.Column<Guid>(type: "uuid", nullable: false),
                    owneruserid = table.Column<Guid>(type: "uuid", nullable: false),
                    cronexpression = table.Column<string>(type: "citext", nullable: false),
                    timezone = table.Column<string>(type: "citext", nullable: false),
                    format = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    recipients = table.Column<string>(type: "text", nullable: false),
                    parametersjson = table.Column<string>(type: "citext", nullable: true),
                    isactive = table.Column<bool>(type: "boolean", nullable: false),
                    lastrunat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    lasterror = table.Column<string>(type: "citext", nullable: true),
                    createdat = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    createdby = table.Column<string>(type: "citext", nullable: true),
                    modifiedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    modifiedby = table.Column<string>(type: "citext", nullable: true),
                    isdeleted = table.Column<bool>(type: "boolean", nullable: false),
                    deletedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    deletedby = table.Column<string>(type: "citext", nullable: true),
                    rowversion = table.Column<byte[]>(type: "bytea", nullable: false),
                    tenantid = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_reportsubscriptions", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "requesttypes",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "citext", nullable: false),
                    name = table.Column<string>(type: "text", nullable: false),
                    icon = table.Column<string>(type: "citext", nullable: false),
                    category = table.Column<string>(type: "citext", nullable: false),
                    formschemajson = table.Column<string>(type: "citext", nullable: false),
                    isactive = table.Column<bool>(type: "boolean", nullable: false),
                    createdat = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    createdby = table.Column<string>(type: "citext", nullable: true),
                    modifiedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    modifiedby = table.Column<string>(type: "citext", nullable: true),
                    isdeleted = table.Column<bool>(type: "boolean", nullable: false),
                    deletedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    deletedby = table.Column<string>(type: "citext", nullable: true),
                    rowversion = table.Column<byte[]>(type: "bytea", nullable: false),
                    tenantid = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_requesttypes", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "roles",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "citext", maxLength: 256, nullable: true),
                    normalizedname = table.Column<string>(type: "citext", maxLength: 256, nullable: true),
                    concurrencystamp = table.Column<string>(type: "citext", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_roles", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "salarystructures",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "citext", nullable: false),
                    name = table.Column<string>(type: "citext", nullable: false),
                    legalentityid = table.Column<Guid>(type: "uuid", nullable: true),
                    gradeid = table.Column<Guid>(type: "uuid", nullable: true),
                    currency = table.Column<string>(type: "citext", nullable: false),
                    isactive = table.Column<bool>(type: "boolean", nullable: false),
                    createdat = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    createdby = table.Column<string>(type: "citext", nullable: true),
                    modifiedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    modifiedby = table.Column<string>(type: "citext", nullable: true),
                    isdeleted = table.Column<bool>(type: "boolean", nullable: false),
                    deletedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    deletedby = table.Column<string>(type: "citext", nullable: true),
                    rowversion = table.Column<byte[]>(type: "bytea", nullable: false),
                    tenantid = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_salarystructures", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "servicerequests",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    number = table.Column<string>(type: "citext", nullable: false),
                    requesttypeid = table.Column<Guid>(type: "uuid", nullable: false),
                    requesttypecode = table.Column<string>(type: "citext", nullable: false),
                    employeeid = table.Column<Guid>(type: "uuid", nullable: false),
                    payloadjson = table.Column<string>(type: "citext", nullable: false),
                    attachmentfileids = table.Column<string>(type: "text", nullable: false),
                    status = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    workflowinstanceid = table.Column<Guid>(type: "uuid", nullable: true),
                    closedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    resolution = table.Column<string>(type: "citext", nullable: true),
                    createdat = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    createdby = table.Column<string>(type: "citext", nullable: true),
                    modifiedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    modifiedby = table.Column<string>(type: "citext", nullable: true),
                    isdeleted = table.Column<bool>(type: "boolean", nullable: false),
                    deletedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    deletedby = table.Column<string>(type: "citext", nullable: true),
                    rowversion = table.Column<byte[]>(type: "bytea", nullable: false),
                    tenantid = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_servicerequests", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "settingdefinitions",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    key = table.Column<string>(type: "citext", maxLength: 100, nullable: false),
                    category = table.Column<string>(type: "citext", nullable: false),
                    label = table.Column<string>(type: "text", nullable: false),
                    description = table.Column<string>(type: "text", nullable: true),
                    jsonschema = table.Column<string>(type: "citext", nullable: false),
                    defaultvaluejson = table.Column<string>(type: "citext", nullable: false),
                    lowestscope = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    highestscope = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    issensitive = table.Column<bool>(type: "boolean", nullable: false),
                    requiredmodule = table.Column<string>(type: "citext", nullable: true),
                    createdat = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    createdby = table.Column<string>(type: "citext", nullable: true),
                    modifiedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    modifiedby = table.Column<string>(type: "citext", nullable: true),
                    isdeleted = table.Column<bool>(type: "boolean", nullable: false),
                    deletedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    deletedby = table.Column<string>(type: "citext", nullable: true),
                    rowversion = table.Column<byte[]>(type: "bytea", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_settingdefinitions", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "settingvalues",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    key = table.Column<string>(type: "citext", maxLength: 100, nullable: false),
                    scope = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    scopevalue = table.Column<string>(type: "citext", maxLength: 100, nullable: false),
                    valuejson = table.Column<string>(type: "citext", nullable: false),
                    version = table.Column<int>(type: "integer", nullable: false),
                    effectivefrom = table.Column<DateOnly>(type: "date", nullable: false),
                    effectiveto = table.Column<DateOnly>(type: "date", nullable: true),
                    changenote = table.Column<string>(type: "citext", nullable: true),
                    createdat = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    createdby = table.Column<string>(type: "citext", nullable: true),
                    modifiedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    modifiedby = table.Column<string>(type: "citext", nullable: true),
                    isdeleted = table.Column<bool>(type: "boolean", nullable: false),
                    deletedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    deletedby = table.Column<string>(type: "citext", nullable: true),
                    rowversion = table.Column<byte[]>(type: "bytea", nullable: false),
                    tenantid = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_settingvalues", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "shiftassignments",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    employeeid = table.Column<Guid>(type: "uuid", nullable: false),
                    shiftid = table.Column<Guid>(type: "uuid", nullable: false),
                    effectivefrom = table.Column<DateOnly>(type: "date", nullable: false),
                    effectiveto = table.Column<DateOnly>(type: "date", nullable: true),
                    notes = table.Column<string>(type: "citext", nullable: true),
                    createdat = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    createdby = table.Column<string>(type: "citext", nullable: true),
                    modifiedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    modifiedby = table.Column<string>(type: "citext", nullable: true),
                    isdeleted = table.Column<bool>(type: "boolean", nullable: false),
                    deletedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    deletedby = table.Column<string>(type: "citext", nullable: true),
                    rowversion = table.Column<byte[]>(type: "bytea", nullable: false),
                    tenantid = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_shiftassignments", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "shifts",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "citext", nullable: false),
                    name = table.Column<string>(type: "citext", nullable: false),
                    starttime = table.Column<TimeOnly>(type: "time without time zone", nullable: false),
                    endtime = table.Column<TimeOnly>(type: "time without time zone", nullable: false),
                    breakminutes = table.Column<int>(type: "integer", nullable: false),
                    graceinminutes = table.Column<int>(type: "integer", nullable: false),
                    graceoutminutes = table.Column<int>(type: "integer", nullable: false),
                    isflexible = table.Column<bool>(type: "boolean", nullable: false),
                    corestart = table.Column<TimeOnly>(type: "time without time zone", nullable: true),
                    coreend = table.Column<TimeOnly>(type: "time without time zone", nullable: true),
                    requiredminutes = table.Column<int>(type: "integer", nullable: false),
                    halfdaythresholdminutes = table.Column<int>(type: "integer", nullable: false),
                    absentthresholdminutes = table.Column<int>(type: "integer", nullable: false),
                    weeklyoffdays = table.Column<string>(type: "text", nullable: false),
                    color = table.Column<string>(type: "citext", nullable: false),
                    overtimeruleid = table.Column<Guid>(type: "uuid", nullable: true),
                    isactive = table.Column<bool>(type: "boolean", nullable: false),
                    createdat = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    createdby = table.Column<string>(type: "citext", nullable: true),
                    modifiedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    modifiedby = table.Column<string>(type: "citext", nullable: true),
                    isdeleted = table.Column<bool>(type: "boolean", nullable: false),
                    deletedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    deletedby = table.Column<string>(type: "citext", nullable: true),
                    rowversion = table.Column<byte[]>(type: "bytea", nullable: false),
                    tenantid = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_shifts", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "storedfiles",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    filename = table.Column<string>(type: "citext", nullable: false),
                    contenttype = table.Column<string>(type: "citext", nullable: false),
                    sizebytes = table.Column<long>(type: "bigint", nullable: false),
                    storagekey = table.Column<string>(type: "citext", maxLength: 500, nullable: false),
                    sha256 = table.Column<string>(type: "citext", nullable: false),
                    category = table.Column<string>(type: "citext", nullable: true),
                    ownerentitytype = table.Column<string>(type: "citext", maxLength: 50, nullable: true),
                    ownerentityid = table.Column<Guid>(type: "uuid", nullable: true),
                    uploadedbyuserid = table.Column<Guid>(type: "uuid", nullable: true),
                    ispublic = table.Column<bool>(type: "boolean", nullable: false),
                    createdat = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    createdby = table.Column<string>(type: "citext", nullable: true),
                    modifiedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    modifiedby = table.Column<string>(type: "citext", nullable: true),
                    isdeleted = table.Column<bool>(type: "boolean", nullable: false),
                    deletedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    deletedby = table.Column<string>(type: "citext", nullable: true),
                    rowversion = table.Column<byte[]>(type: "bytea", nullable: false),
                    tenantid = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_storedfiles", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "subscriptions",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    planid = table.Column<Guid>(type: "uuid", nullable: false),
                    billingcycle = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    currency = table.Column<string>(type: "citext", nullable: false),
                    status = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    seats = table.Column<int>(type: "integer", nullable: false),
                    unitprice = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    trialendsat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    currentperiodstart = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    currentperiodend = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    cancelledat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    cancelatperiodend = table.Column<bool>(type: "boolean", nullable: false),
                    externalcustomerid = table.Column<string>(type: "citext", nullable: true),
                    externalsubscriptionid = table.Column<string>(type: "citext", nullable: true),
                    pendingplanid = table.Column<Guid>(type: "uuid", nullable: true),
                    pendingcycle = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    createdat = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    createdby = table.Column<string>(type: "citext", nullable: true),
                    modifiedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    modifiedby = table.Column<string>(type: "citext", nullable: true),
                    isdeleted = table.Column<bool>(type: "boolean", nullable: false),
                    deletedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    deletedby = table.Column<string>(type: "citext", nullable: true),
                    rowversion = table.Column<byte[]>(type: "bytea", nullable: false),
                    tenantid = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_subscriptions", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "teams",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    departmentid = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "citext", nullable: false),
                    leademployeeid = table.Column<Guid>(type: "uuid", nullable: true),
                    isactive = table.Column<bool>(type: "boolean", nullable: false),
                    createdat = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    createdby = table.Column<string>(type: "citext", nullable: true),
                    modifiedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    modifiedby = table.Column<string>(type: "citext", nullable: true),
                    isdeleted = table.Column<bool>(type: "boolean", nullable: false),
                    deletedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    deletedby = table.Column<string>(type: "citext", nullable: true),
                    rowversion = table.Column<byte[]>(type: "bytea", nullable: false),
                    tenantid = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_teams", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "tenants",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "citext", maxLength: 200, nullable: false),
                    subdomain = table.Column<string>(type: "citext", maxLength: 63, nullable: false),
                    status = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    defaultculture = table.Column<string>(type: "citext", nullable: false),
                    defaulttimezone = table.Column<string>(type: "citext", nullable: false),
                    basecurrency = table.Column<string>(type: "citext", nullable: false),
                    primarycountrycode = table.Column<string>(type: "citext", nullable: true),
                    contactemail = table.Column<string>(type: "citext", nullable: true),
                    branding = table.Column<string>(type: "text", nullable: false),
                    connectionstring = table.Column<string>(type: "citext", nullable: true),
                    onboardingstep = table.Column<int>(type: "integer", nullable: false),
                    suspendedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    suspensionreason = table.Column<string>(type: "citext", nullable: true),
                    storageusedbytes = table.Column<long>(type: "bigint", nullable: false),
                    createdat = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    createdby = table.Column<string>(type: "citext", nullable: true),
                    modifiedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    modifiedby = table.Column<string>(type: "citext", nullable: true),
                    isdeleted = table.Column<bool>(type: "boolean", nullable: false),
                    deletedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    deletedby = table.Column<string>(type: "citext", nullable: true),
                    rowversion = table.Column<byte[]>(type: "bytea", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_tenants", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "timesheets",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    employeeid = table.Column<Guid>(type: "uuid", nullable: false),
                    weekstart = table.Column<DateOnly>(type: "date", nullable: false),
                    issubmitted = table.Column<bool>(type: "boolean", nullable: false),
                    isapproved = table.Column<bool>(type: "boolean", nullable: false),
                    createdat = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    createdby = table.Column<string>(type: "citext", nullable: true),
                    modifiedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    modifiedby = table.Column<string>(type: "citext", nullable: true),
                    isdeleted = table.Column<bool>(type: "boolean", nullable: false),
                    deletedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    deletedby = table.Column<string>(type: "citext", nullable: true),
                    rowversion = table.Column<byte[]>(type: "bytea", nullable: false),
                    tenantid = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_timesheets", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "translationoverrides",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    language = table.Column<string>(type: "citext", maxLength: 10, nullable: false),
                    key = table.Column<string>(type: "citext", maxLength: 200, nullable: false),
                    value = table.Column<string>(type: "citext", nullable: false),
                    createdat = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    createdby = table.Column<string>(type: "citext", nullable: true),
                    modifiedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    modifiedby = table.Column<string>(type: "citext", nullable: true),
                    isdeleted = table.Column<bool>(type: "boolean", nullable: false),
                    deletedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    deletedby = table.Column<string>(type: "citext", nullable: true),
                    rowversion = table.Column<byte[]>(type: "bytea", nullable: false),
                    tenantid = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_translationoverrides", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "usergroups",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "citext", maxLength: 50, nullable: false),
                    name = table.Column<string>(type: "text", nullable: false),
                    description = table.Column<string>(type: "citext", nullable: true),
                    defaultscope = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    issystem = table.Column<bool>(type: "boolean", nullable: false),
                    unmaskedfields = table.Column<string>(type: "text", nullable: false),
                    createdat = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    createdby = table.Column<string>(type: "citext", nullable: true),
                    modifiedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    modifiedby = table.Column<string>(type: "citext", nullable: true),
                    isdeleted = table.Column<bool>(type: "boolean", nullable: false),
                    deletedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    deletedby = table.Column<string>(type: "citext", nullable: true),
                    rowversion = table.Column<byte[]>(type: "bytea", nullable: false),
                    tenantid = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_usergroups", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "users",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenantid = table.Column<Guid>(type: "uuid", nullable: true),
                    displayname = table.Column<string>(type: "citext", maxLength: 200, nullable: false),
                    employeeid = table.Column<Guid>(type: "uuid", nullable: true),
                    isactive = table.Column<bool>(type: "boolean", nullable: false),
                    istenantadmin = table.Column<bool>(type: "boolean", nullable: false),
                    isplatformadmin = table.Column<bool>(type: "boolean", nullable: false),
                    culture = table.Column<string>(type: "citext", maxLength: 10, nullable: false),
                    timezone = table.Column<string>(type: "citext", maxLength: 64, nullable: false),
                    mustchangepassword = table.Column<bool>(type: "boolean", nullable: false),
                    createdat = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    lastloginat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    passwordchangedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    securityversion = table.Column<int>(type: "integer", nullable: false),
                    username = table.Column<string>(type: "citext", maxLength: 256, nullable: true),
                    normalizedusername = table.Column<string>(type: "citext", maxLength: 256, nullable: true),
                    email = table.Column<string>(type: "citext", maxLength: 256, nullable: true),
                    normalizedemail = table.Column<string>(type: "citext", maxLength: 256, nullable: true),
                    emailconfirmed = table.Column<bool>(type: "boolean", nullable: false),
                    passwordhash = table.Column<string>(type: "citext", nullable: true),
                    securitystamp = table.Column<string>(type: "citext", nullable: true),
                    concurrencystamp = table.Column<string>(type: "citext", nullable: true),
                    phonenumber = table.Column<string>(type: "citext", nullable: true),
                    phonenumberconfirmed = table.Column<bool>(type: "boolean", nullable: false),
                    twofactorenabled = table.Column<bool>(type: "boolean", nullable: false),
                    lockoutend = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    lockoutenabled = table.Column<bool>(type: "boolean", nullable: false),
                    accessfailedcount = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_users", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "webhookdeliveries",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    subscriptionid = table.Column<Guid>(type: "uuid", nullable: false),
                    eventtype = table.Column<string>(type: "citext", nullable: false),
                    payload = table.Column<string>(type: "citext", nullable: false),
                    responsestatus = table.Column<int>(type: "integer", nullable: true),
                    succeeded = table.Column<bool>(type: "boolean", nullable: false),
                    attempt = table.Column<int>(type: "integer", nullable: false),
                    at = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    error = table.Column<string>(type: "citext", nullable: true),
                    createdat = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    createdby = table.Column<string>(type: "citext", nullable: true),
                    modifiedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    modifiedby = table.Column<string>(type: "citext", nullable: true),
                    isdeleted = table.Column<bool>(type: "boolean", nullable: false),
                    deletedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    deletedby = table.Column<string>(type: "citext", nullable: true),
                    rowversion = table.Column<byte[]>(type: "bytea", nullable: false),
                    tenantid = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_webhookdeliveries", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "webhooksubscriptions",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "citext", nullable: false),
                    url = table.Column<string>(type: "citext", nullable: false),
                    events = table.Column<string>(type: "text", nullable: false),
                    secret = table.Column<string>(type: "citext", nullable: false),
                    isactive = table.Column<bool>(type: "boolean", nullable: false),
                    consecutivefailures = table.Column<int>(type: "integer", nullable: false),
                    createdat = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    createdby = table.Column<string>(type: "citext", nullable: true),
                    modifiedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    modifiedby = table.Column<string>(type: "citext", nullable: true),
                    isdeleted = table.Column<bool>(type: "boolean", nullable: false),
                    deletedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    deletedby = table.Column<string>(type: "citext", nullable: true),
                    rowversion = table.Column<byte[]>(type: "bytea", nullable: false),
                    tenantid = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_webhooksubscriptions", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "workflowdefinitions",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "citext", nullable: false),
                    name = table.Column<string>(type: "citext", nullable: false),
                    subjecttype = table.Column<string>(type: "citext", nullable: false),
                    version = table.Column<int>(type: "integer", nullable: false),
                    isactive = table.Column<bool>(type: "boolean", nullable: false),
                    priority = table.Column<int>(type: "integer", nullable: false),
                    triggercondition = table.Column<string>(type: "citext", nullable: true),
                    autoapprovewhennoapprover = table.Column<bool>(type: "boolean", nullable: false),
                    allowcancelbyinitiator = table.Column<bool>(type: "boolean", nullable: false),
                    designerjson = table.Column<string>(type: "citext", nullable: false),
                    createdat = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    createdby = table.Column<string>(type: "citext", nullable: true),
                    modifiedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    modifiedby = table.Column<string>(type: "citext", nullable: true),
                    isdeleted = table.Column<bool>(type: "boolean", nullable: false),
                    deletedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    deletedby = table.Column<string>(type: "citext", nullable: true),
                    rowversion = table.Column<byte[]>(type: "bytea", nullable: false),
                    tenantid = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_workflowdefinitions", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "workflowinstances",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    workflowdefinitionid = table.Column<Guid>(type: "uuid", nullable: false),
                    definitionversion = table.Column<int>(type: "integer", nullable: false),
                    subjecttype = table.Column<string>(type: "citext", maxLength: 50, nullable: false),
                    subjectid = table.Column<Guid>(type: "uuid", nullable: false),
                    subjecttitle = table.Column<string>(type: "citext", nullable: false),
                    subjectsummary = table.Column<string>(type: "citext", nullable: true),
                    initiatoruserid = table.Column<Guid>(type: "uuid", nullable: false),
                    initiatoremployeeid = table.Column<Guid>(type: "uuid", nullable: true),
                    status = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    currentsequence = table.Column<int>(type: "integer", nullable: false),
                    totalsequences = table.Column<int>(type: "integer", nullable: false),
                    submittedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    completedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    plannedsteps = table.Column<string>(type: "text", nullable: false),
                    createdat = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    createdby = table.Column<string>(type: "citext", nullable: true),
                    modifiedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    modifiedby = table.Column<string>(type: "citext", nullable: true),
                    isdeleted = table.Column<bool>(type: "boolean", nullable: false),
                    deletedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    deletedby = table.Column<string>(type: "citext", nullable: true),
                    rowversion = table.Column<byte[]>(type: "bytea", nullable: false),
                    tenantid = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_workflowinstances", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "assetassignments",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    assetid = table.Column<Guid>(type: "uuid", nullable: false),
                    employeeid = table.Column<Guid>(type: "uuid", nullable: false),
                    assignedon = table.Column<DateOnly>(type: "date", nullable: false),
                    expectedreturnon = table.Column<DateOnly>(type: "date", nullable: true),
                    returnedon = table.Column<DateOnly>(type: "date", nullable: true),
                    conditionout = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    conditionin = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    handoversignaturefileid = table.Column<Guid>(type: "uuid", nullable: true),
                    returnsignaturefileid = table.Column<Guid>(type: "uuid", nullable: true),
                    notes = table.Column<string>(type: "citext", nullable: true),
                    createdat = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    createdby = table.Column<string>(type: "citext", nullable: true),
                    modifiedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    modifiedby = table.Column<string>(type: "citext", nullable: true),
                    isdeleted = table.Column<bool>(type: "boolean", nullable: false),
                    deletedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    deletedby = table.Column<string>(type: "citext", nullable: true),
                    rowversion = table.Column<byte[]>(type: "bytea", nullable: false),
                    tenantid = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_assetassignments", x => x.id);
                    table.ForeignKey(
                        name: "FK_assetassignments_assets_assetid",
                        column: x => x.assetid,
                        principalTable: "assets",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "maintenancerecords",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    assetid = table.Column<Guid>(type: "uuid", nullable: false),
                    startedon = table.Column<DateOnly>(type: "date", nullable: false),
                    completedon = table.Column<DateOnly>(type: "date", nullable: true),
                    description = table.Column<string>(type: "citext", nullable: false),
                    vendor = table.Column<string>(type: "citext", nullable: true),
                    cost = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: true),
                    resolution = table.Column<string>(type: "citext", nullable: true),
                    createdat = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    createdby = table.Column<string>(type: "citext", nullable: true),
                    modifiedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    modifiedby = table.Column<string>(type: "citext", nullable: true),
                    isdeleted = table.Column<bool>(type: "boolean", nullable: false),
                    deletedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    deletedby = table.Column<string>(type: "citext", nullable: true),
                    rowversion = table.Column<byte[]>(type: "bytea", nullable: false),
                    tenantid = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_maintenancerecords", x => x.id);
                    table.ForeignKey(
                        name: "FK_maintenancerecords_assets_assetid",
                        column: x => x.assetid,
                        principalTable: "assets",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "attendancepunches",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    attendancerecordid = table.Column<Guid>(type: "uuid", nullable: false),
                    timestamputc = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    type = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    source = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    latitude = table.Column<double>(type: "double precision", nullable: true),
                    longitude = table.Column<double>(type: "double precision", nullable: true),
                    withingeofence = table.Column<bool>(type: "boolean", nullable: true),
                    selfiefileid = table.Column<Guid>(type: "uuid", nullable: true),
                    deviceid = table.Column<string>(type: "citext", nullable: true),
                    clientid = table.Column<string>(type: "citext", maxLength: 100, nullable: true),
                    notes = table.Column<string>(type: "citext", nullable: true),
                    createdat = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    createdby = table.Column<string>(type: "citext", nullable: true),
                    modifiedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    modifiedby = table.Column<string>(type: "citext", nullable: true),
                    isdeleted = table.Column<bool>(type: "boolean", nullable: false),
                    deletedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    deletedby = table.Column<string>(type: "citext", nullable: true),
                    rowversion = table.Column<byte[]>(type: "bytea", nullable: false),
                    tenantid = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_attendancepunches", x => x.id);
                    table.ForeignKey(
                        name: "FK_attendancepunches_attendancerecords_attendancerecordid",
                        column: x => x.attendancerecordid,
                        principalTable: "attendancerecords",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "dashboardwidgets",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    dashboardid = table.Column<Guid>(type: "uuid", nullable: false),
                    type = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    title = table.Column<string>(type: "text", nullable: false),
                    datasetcode = table.Column<string>(type: "citext", nullable: true),
                    configjson = table.Column<string>(type: "citext", nullable: false),
                    x = table.Column<int>(type: "integer", nullable: false),
                    y = table.Column<int>(type: "integer", nullable: false),
                    w = table.Column<int>(type: "integer", nullable: false),
                    h = table.Column<int>(type: "integer", nullable: false),
                    createdat = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    createdby = table.Column<string>(type: "citext", nullable: true),
                    modifiedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    modifiedby = table.Column<string>(type: "citext", nullable: true),
                    isdeleted = table.Column<bool>(type: "boolean", nullable: false),
                    deletedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    deletedby = table.Column<string>(type: "citext", nullable: true),
                    rowversion = table.Column<byte[]>(type: "bytea", nullable: false),
                    tenantid = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_dashboardwidgets", x => x.id);
                    table.ForeignKey(
                        name: "FK_dashboardwidgets_dashboards_dashboardid",
                        column: x => x.dashboardid,
                        principalTable: "dashboards",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "bankaccounts",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    employeeid = table.Column<Guid>(type: "uuid", nullable: false),
                    bankname = table.Column<string>(type: "citext", nullable: false),
                    accountname = table.Column<string>(type: "citext", nullable: false),
                    accountnumber = table.Column<string>(type: "citext", nullable: false),
                    iban = table.Column<string>(type: "citext", nullable: true),
                    routingcode = table.Column<string>(type: "citext", nullable: true),
                    swiftcode = table.Column<string>(type: "citext", nullable: true),
                    currency = table.Column<string>(type: "citext", nullable: false),
                    isprimary = table.Column<bool>(type: "boolean", nullable: false),
                    splitpercentage = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: true),
                    createdat = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    createdby = table.Column<string>(type: "citext", nullable: true),
                    modifiedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    modifiedby = table.Column<string>(type: "citext", nullable: true),
                    isdeleted = table.Column<bool>(type: "boolean", nullable: false),
                    deletedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    deletedby = table.Column<string>(type: "citext", nullable: true),
                    rowversion = table.Column<byte[]>(type: "bytea", nullable: false),
                    tenantid = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_bankaccounts", x => x.id);
                    table.ForeignKey(
                        name: "FK_bankaccounts_employees_employeeid",
                        column: x => x.employeeid,
                        principalTable: "employees",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "checklistitems",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    employeeid = table.Column<Guid>(type: "uuid", nullable: false),
                    kind = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    title = table.Column<string>(type: "citext", nullable: false),
                    ownerrole = table.Column<string>(type: "citext", nullable: true),
                    duedate = table.Column<DateOnly>(type: "date", nullable: true),
                    isblocking = table.Column<bool>(type: "boolean", nullable: false),
                    order = table.Column<int>(type: "integer", nullable: false),
                    iscompleted = table.Column<bool>(type: "boolean", nullable: false),
                    completedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    completedby = table.Column<string>(type: "citext", nullable: true),
                    createdat = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    createdby = table.Column<string>(type: "citext", nullable: true),
                    modifiedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    modifiedby = table.Column<string>(type: "citext", nullable: true),
                    isdeleted = table.Column<bool>(type: "boolean", nullable: false),
                    deletedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    deletedby = table.Column<string>(type: "citext", nullable: true),
                    rowversion = table.Column<byte[]>(type: "bytea", nullable: false),
                    tenantid = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_checklistitems", x => x.id);
                    table.ForeignKey(
                        name: "FK_checklistitems_employees_employeeid",
                        column: x => x.employeeid,
                        principalTable: "employees",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "dependents",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    employeeid = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "citext", nullable: false),
                    relation = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    dateofbirth = table.Column<DateOnly>(type: "date", nullable: true),
                    gender = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    nationality = table.Column<string>(type: "citext", nullable: true),
                    isinsured = table.Column<bool>(type: "boolean", nullable: false),
                    createdat = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    createdby = table.Column<string>(type: "citext", nullable: true),
                    modifiedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    modifiedby = table.Column<string>(type: "citext", nullable: true),
                    isdeleted = table.Column<bool>(type: "boolean", nullable: false),
                    deletedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    deletedby = table.Column<string>(type: "citext", nullable: true),
                    rowversion = table.Column<byte[]>(type: "bytea", nullable: false),
                    tenantid = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_dependents", x => x.id);
                    table.ForeignKey(
                        name: "FK_dependents_employees_employeeid",
                        column: x => x.employeeid,
                        principalTable: "employees",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "employeedocuments",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    employeeid = table.Column<Guid>(type: "uuid", nullable: false),
                    documenttype = table.Column<string>(type: "citext", nullable: false),
                    number = table.Column<string>(type: "citext", nullable: false),
                    issuingcountry = table.Column<string>(type: "citext", nullable: true),
                    issuedate = table.Column<DateOnly>(type: "date", nullable: true),
                    expirydate = table.Column<DateOnly>(type: "date", nullable: true),
                    fileid = table.Column<Guid>(type: "uuid", nullable: true),
                    lastexpiryalerton = table.Column<DateOnly>(type: "date", nullable: true),
                    createdat = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    createdby = table.Column<string>(type: "citext", nullable: true),
                    modifiedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    modifiedby = table.Column<string>(type: "citext", nullable: true),
                    isdeleted = table.Column<bool>(type: "boolean", nullable: false),
                    deletedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    deletedby = table.Column<string>(type: "citext", nullable: true),
                    rowversion = table.Column<byte[]>(type: "bytea", nullable: false),
                    tenantid = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_employeedocuments", x => x.id);
                    table.ForeignKey(
                        name: "FK_employeedocuments_employees_employeeid",
                        column: x => x.employeeid,
                        principalTable: "employees",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "employmentcontracts",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    employeeid = table.Column<Guid>(type: "uuid", nullable: false),
                    contractnumber = table.Column<string>(type: "citext", nullable: false),
                    contracttype = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    employmenttype = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    effectivefrom = table.Column<DateOnly>(type: "date", nullable: false),
                    effectiveto = table.Column<DateOnly>(type: "date", nullable: true),
                    noticeperioddays = table.Column<int>(type: "integer", nullable: false),
                    probationmonths = table.Column<int>(type: "integer", nullable: false),
                    weeklyhours = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    documentfileid = table.Column<Guid>(type: "uuid", nullable: true),
                    createdat = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    createdby = table.Column<string>(type: "citext", nullable: true),
                    modifiedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    modifiedby = table.Column<string>(type: "citext", nullable: true),
                    isdeleted = table.Column<bool>(type: "boolean", nullable: false),
                    deletedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    deletedby = table.Column<string>(type: "citext", nullable: true),
                    rowversion = table.Column<byte[]>(type: "bytea", nullable: false),
                    tenantid = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_employmentcontracts", x => x.id);
                    table.ForeignKey(
                        name: "FK_employmentcontracts_employees_employeeid",
                        column: x => x.employeeid,
                        principalTable: "employees",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "jobassignments",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    employeeid = table.Column<Guid>(type: "uuid", nullable: false),
                    legalentityid = table.Column<Guid>(type: "uuid", nullable: false),
                    branchid = table.Column<Guid>(type: "uuid", nullable: true),
                    departmentid = table.Column<Guid>(type: "uuid", nullable: false),
                    teamid = table.Column<Guid>(type: "uuid", nullable: true),
                    positionid = table.Column<Guid>(type: "uuid", nullable: true),
                    gradeid = table.Column<Guid>(type: "uuid", nullable: true),
                    managerid = table.Column<Guid>(type: "uuid", nullable: true),
                    costcenterid = table.Column<Guid>(type: "uuid", nullable: true),
                    jobtitle = table.Column<string>(type: "citext", nullable: false),
                    effectivefrom = table.Column<DateOnly>(type: "date", nullable: false),
                    effectiveto = table.Column<DateOnly>(type: "date", nullable: true),
                    reason = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    notes = table.Column<string>(type: "citext", nullable: true),
                    createdat = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    createdby = table.Column<string>(type: "citext", nullable: true),
                    modifiedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    modifiedby = table.Column<string>(type: "citext", nullable: true),
                    isdeleted = table.Column<bool>(type: "boolean", nullable: false),
                    deletedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    deletedby = table.Column<string>(type: "citext", nullable: true),
                    rowversion = table.Column<byte[]>(type: "bytea", nullable: false),
                    tenantid = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_jobassignments", x => x.id);
                    table.ForeignKey(
                        name: "FK_jobassignments_employees_employeeid",
                        column: x => x.employeeid,
                        principalTable: "employees",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "salaryrecords",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    employeeid = table.Column<Guid>(type: "uuid", nullable: false),
                    currency = table.Column<string>(type: "citext", nullable: false),
                    effectivefrom = table.Column<DateOnly>(type: "date", nullable: false),
                    effectiveto = table.Column<DateOnly>(type: "date", nullable: true),
                    reason = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    salarystructureid = table.Column<Guid>(type: "uuid", nullable: true),
                    notes = table.Column<string>(type: "citext", nullable: true),
                    createdat = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    createdby = table.Column<string>(type: "citext", nullable: true),
                    modifiedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    modifiedby = table.Column<string>(type: "citext", nullable: true),
                    isdeleted = table.Column<bool>(type: "boolean", nullable: false),
                    deletedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    deletedby = table.Column<string>(type: "citext", nullable: true),
                    rowversion = table.Column<byte[]>(type: "bytea", nullable: false),
                    tenantid = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_salaryrecords", x => x.id);
                    table.ForeignKey(
                        name: "FK_salaryrecords_employees_employeeid",
                        column: x => x.employeeid,
                        principalTable: "employees",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "holidays",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    holidaycalendarid = table.Column<Guid>(type: "uuid", nullable: false),
                    date = table.Column<DateOnly>(type: "date", nullable: false),
                    name = table.Column<string>(type: "text", nullable: false),
                    isoptional = table.Column<bool>(type: "boolean", nullable: false),
                    ishalfday = table.Column<bool>(type: "boolean", nullable: false),
                    createdat = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    createdby = table.Column<string>(type: "citext", nullable: true),
                    modifiedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    modifiedby = table.Column<string>(type: "citext", nullable: true),
                    isdeleted = table.Column<bool>(type: "boolean", nullable: false),
                    deletedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    deletedby = table.Column<string>(type: "citext", nullable: true),
                    rowversion = table.Column<byte[]>(type: "bytea", nullable: false),
                    tenantid = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_holidays", x => x.id);
                    table.ForeignKey(
                        name: "FK_holidays_holidaycalendars_holidaycalendarid",
                        column: x => x.holidaycalendarid,
                        principalTable: "holidaycalendars",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "invoicelines",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    invoiceid = table.Column<Guid>(type: "uuid", nullable: false),
                    description = table.Column<string>(type: "citext", nullable: false),
                    quantity = table.Column<int>(type: "integer", nullable: false),
                    unitprice = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    createdat = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    createdby = table.Column<string>(type: "citext", nullable: true),
                    modifiedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    modifiedby = table.Column<string>(type: "citext", nullable: true),
                    isdeleted = table.Column<bool>(type: "boolean", nullable: false),
                    deletedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    deletedby = table.Column<string>(type: "citext", nullable: true),
                    rowversion = table.Column<byte[]>(type: "bytea", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_invoicelines", x => x.id);
                    table.ForeignKey(
                        name: "FK_invoicelines_invoices_invoiceid",
                        column: x => x.invoiceid,
                        principalTable: "invoices",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "loanrepayments",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    loanid = table.Column<Guid>(type: "uuid", nullable: false),
                    year = table.Column<int>(type: "integer", nullable: false),
                    month = table.Column<int>(type: "integer", nullable: false),
                    amount = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    payrollrunid = table.Column<Guid>(type: "uuid", nullable: true),
                    createdat = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    createdby = table.Column<string>(type: "citext", nullable: true),
                    modifiedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    modifiedby = table.Column<string>(type: "citext", nullable: true),
                    isdeleted = table.Column<bool>(type: "boolean", nullable: false),
                    deletedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    deletedby = table.Column<string>(type: "citext", nullable: true),
                    rowversion = table.Column<byte[]>(type: "bytea", nullable: false),
                    tenantid = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_loanrepayments", x => x.id);
                    table.ForeignKey(
                        name: "FK_loanrepayments_loans_loanid",
                        column: x => x.loanid,
                        principalTable: "loans",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "lookupvalues",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    lookuptypeid = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "citext", nullable: false),
                    label = table.Column<string>(type: "text", nullable: false),
                    order = table.Column<int>(type: "integer", nullable: false),
                    parentcode = table.Column<string>(type: "citext", nullable: true),
                    metadatajson = table.Column<string>(type: "citext", nullable: true),
                    isactive = table.Column<bool>(type: "boolean", nullable: false),
                    createdat = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    createdby = table.Column<string>(type: "citext", nullable: true),
                    modifiedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    modifiedby = table.Column<string>(type: "citext", nullable: true),
                    isdeleted = table.Column<bool>(type: "boolean", nullable: false),
                    deletedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    deletedby = table.Column<string>(type: "citext", nullable: true),
                    rowversion = table.Column<byte[]>(type: "bytea", nullable: false),
                    tenantid = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_lookupvalues", x => x.id);
                    table.ForeignKey(
                        name: "FK_lookupvalues_lookuptypes_lookuptypeid",
                        column: x => x.lookuptypeid,
                        principalTable: "lookuptypes",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "payslips",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    payrollrunid = table.Column<Guid>(type: "uuid", nullable: false),
                    employeeid = table.Column<Guid>(type: "uuid", nullable: false),
                    employeenumber = table.Column<string>(type: "citext", maxLength: 50, nullable: false),
                    employeename = table.Column<string>(type: "citext", maxLength: 300, nullable: false),
                    departmentid = table.Column<Guid>(type: "uuid", nullable: true),
                    costcenterid = table.Column<Guid>(type: "uuid", nullable: true),
                    currency = table.Column<string>(type: "citext", maxLength: 3, nullable: false),
                    workingdays = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    paiddays = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    lopdays = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    overtimehours = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    grossearnings = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    totaldeductions = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    employercontributions = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    netpay = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    bankname = table.Column<string>(type: "citext", nullable: true),
                    bankaccount = table.Column<string>(type: "citext", nullable: true),
                    iban = table.Column<string>(type: "citext", nullable: true),
                    routingcode = table.Column<string>(type: "citext", nullable: true),
                    warnings = table.Column<string>(type: "citext", nullable: true),
                    isonhold = table.Column<bool>(type: "boolean", nullable: false),
                    pdffileid = table.Column<Guid>(type: "uuid", nullable: true),
                    createdat = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    createdby = table.Column<string>(type: "citext", nullable: true),
                    modifiedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    modifiedby = table.Column<string>(type: "citext", nullable: true),
                    isdeleted = table.Column<bool>(type: "boolean", nullable: false),
                    deletedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    deletedby = table.Column<string>(type: "citext", nullable: true),
                    rowversion = table.Column<byte[]>(type: "bytea", nullable: false),
                    tenantid = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_payslips", x => x.id);
                    table.ForeignKey(
                        name: "FK_payslips_payrollruns_payrollrunid",
                        column: x => x.payrollrunid,
                        principalTable: "payrollruns",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "planprices",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    planid = table.Column<Guid>(type: "uuid", nullable: false),
                    currency = table.Column<string>(type: "citext", nullable: false),
                    monthlyperemployee = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    annualperemployee = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    createdat = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    createdby = table.Column<string>(type: "citext", nullable: true),
                    modifiedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    modifiedby = table.Column<string>(type: "citext", nullable: true),
                    isdeleted = table.Column<bool>(type: "boolean", nullable: false),
                    deletedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    deletedby = table.Column<string>(type: "citext", nullable: true),
                    rowversion = table.Column<byte[]>(type: "bytea", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_planprices", x => x.id);
                    table.ForeignKey(
                        name: "FK_planprices_plans_planid",
                        column: x => x.planid,
                        principalTable: "plans",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "roleclaims",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    roleid = table.Column<Guid>(type: "uuid", nullable: false),
                    claimtype = table.Column<string>(type: "citext", nullable: true),
                    claimvalue = table.Column<string>(type: "citext", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_roleclaims", x => x.id);
                    table.ForeignKey(
                        name: "FK_roleclaims_roles_roleid",
                        column: x => x.roleid,
                        principalTable: "roles",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "salarystructurelines",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    salarystructureid = table.Column<Guid>(type: "uuid", nullable: false),
                    componentcode = table.Column<string>(type: "citext", nullable: false),
                    defaultamount = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: true),
                    formula = table.Column<string>(type: "citext", nullable: true),
                    createdat = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    createdby = table.Column<string>(type: "citext", nullable: true),
                    modifiedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    modifiedby = table.Column<string>(type: "citext", nullable: true),
                    isdeleted = table.Column<bool>(type: "boolean", nullable: false),
                    deletedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    deletedby = table.Column<string>(type: "citext", nullable: true),
                    rowversion = table.Column<byte[]>(type: "bytea", nullable: false),
                    tenantid = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_salarystructurelines", x => x.id);
                    table.ForeignKey(
                        name: "FK_salarystructurelines_salarystructures_salarystructureid",
                        column: x => x.salarystructureid,
                        principalTable: "salarystructures",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "timesheetentries",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    timesheetid = table.Column<Guid>(type: "uuid", nullable: false),
                    date = table.Column<DateOnly>(type: "date", nullable: false),
                    project = table.Column<string>(type: "citext", nullable: false),
                    task = table.Column<string>(type: "citext", nullable: true),
                    hours = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    notes = table.Column<string>(type: "citext", nullable: true),
                    createdat = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    createdby = table.Column<string>(type: "citext", nullable: true),
                    modifiedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    modifiedby = table.Column<string>(type: "citext", nullable: true),
                    isdeleted = table.Column<bool>(type: "boolean", nullable: false),
                    deletedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    deletedby = table.Column<string>(type: "citext", nullable: true),
                    rowversion = table.Column<byte[]>(type: "bytea", nullable: false),
                    tenantid = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_timesheetentries", x => x.id);
                    table.ForeignKey(
                        name: "FK_timesheetentries_timesheets_timesheetid",
                        column: x => x.timesheetid,
                        principalTable: "timesheets",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "grouppermissions",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    usergroupid = table.Column<Guid>(type: "uuid", nullable: false),
                    permissioncode = table.Column<string>(type: "citext", nullable: false),
                    createdat = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    createdby = table.Column<string>(type: "citext", nullable: true),
                    modifiedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    modifiedby = table.Column<string>(type: "citext", nullable: true),
                    isdeleted = table.Column<bool>(type: "boolean", nullable: false),
                    deletedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    deletedby = table.Column<string>(type: "citext", nullable: true),
                    rowversion = table.Column<byte[]>(type: "bytea", nullable: false),
                    tenantid = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_grouppermissions", x => x.id);
                    table.ForeignKey(
                        name: "FK_grouppermissions_usergroups_usergroupid",
                        column: x => x.usergroupid,
                        principalTable: "usergroups",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "usergroupmembers",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    usergroupid = table.Column<Guid>(type: "uuid", nullable: false),
                    userid = table.Column<Guid>(type: "uuid", nullable: false),
                    datascope = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    scopevalue = table.Column<string>(type: "citext", nullable: true),
                    createdat = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    createdby = table.Column<string>(type: "citext", nullable: true),
                    modifiedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    modifiedby = table.Column<string>(type: "citext", nullable: true),
                    isdeleted = table.Column<bool>(type: "boolean", nullable: false),
                    deletedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    deletedby = table.Column<string>(type: "citext", nullable: true),
                    rowversion = table.Column<byte[]>(type: "bytea", nullable: false),
                    tenantid = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_usergroupmembers", x => x.id);
                    table.ForeignKey(
                        name: "FK_usergroupmembers_usergroups_usergroupid",
                        column: x => x.usergroupid,
                        principalTable: "usergroups",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "userclaims",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    userid = table.Column<Guid>(type: "uuid", nullable: false),
                    claimtype = table.Column<string>(type: "citext", nullable: true),
                    claimvalue = table.Column<string>(type: "citext", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_userclaims", x => x.id);
                    table.ForeignKey(
                        name: "FK_userclaims_users_userid",
                        column: x => x.userid,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "userlogins",
                columns: table => new
                {
                    loginprovider = table.Column<string>(type: "citext", nullable: false),
                    providerkey = table.Column<string>(type: "citext", nullable: false),
                    providerdisplayname = table.Column<string>(type: "citext", nullable: true),
                    userid = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_userlogins", x => new { x.loginprovider, x.providerkey });
                    table.ForeignKey(
                        name: "FK_userlogins_users_userid",
                        column: x => x.userid,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "userroles",
                columns: table => new
                {
                    userid = table.Column<Guid>(type: "uuid", nullable: false),
                    roleid = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_userroles", x => new { x.userid, x.roleid });
                    table.ForeignKey(
                        name: "FK_userroles_roles_roleid",
                        column: x => x.roleid,
                        principalTable: "roles",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_userroles_users_userid",
                        column: x => x.userid,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "usertokens",
                columns: table => new
                {
                    userid = table.Column<Guid>(type: "uuid", nullable: false),
                    loginprovider = table.Column<string>(type: "citext", nullable: false),
                    name = table.Column<string>(type: "citext", nullable: false),
                    value = table.Column<string>(type: "citext", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_usertokens", x => new { x.userid, x.loginprovider, x.name });
                    table.ForeignKey(
                        name: "FK_usertokens_users_userid",
                        column: x => x.userid,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "workflowstepdefinitions",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    workflowdefinitionid = table.Column<Guid>(type: "uuid", nullable: false),
                    sequence = table.Column<int>(type: "integer", nullable: false),
                    name = table.Column<string>(type: "citext", nullable: false),
                    approvertype = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    approvervalue = table.Column<string>(type: "citext", nullable: true),
                    mode = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    condition = table.Column<string>(type: "citext", nullable: true),
                    slahours = table.Column<int>(type: "integer", nullable: true),
                    slaaction = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    escalatetotype = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    escalatetovalue = table.Column<string>(type: "citext", nullable: true),
                    allowdelegation = table.Column<bool>(type: "boolean", nullable: false),
                    skipifapproverisinitiator = table.Column<bool>(type: "boolean", nullable: false),
                    requirecomment = table.Column<bool>(type: "boolean", nullable: false),
                    nodeid = table.Column<string>(type: "citext", nullable: true),
                    createdat = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    createdby = table.Column<string>(type: "citext", nullable: true),
                    modifiedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    modifiedby = table.Column<string>(type: "citext", nullable: true),
                    isdeleted = table.Column<bool>(type: "boolean", nullable: false),
                    deletedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    deletedby = table.Column<string>(type: "citext", nullable: true),
                    rowversion = table.Column<byte[]>(type: "bytea", nullable: false),
                    tenantid = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_workflowstepdefinitions", x => x.id);
                    table.ForeignKey(
                        name: "FK_workflowstepdefinitions_workflowdefinitions_workflowdefinit~",
                        column: x => x.workflowdefinitionid,
                        principalTable: "workflowdefinitions",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "workflowhistoryentries",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    workflowinstanceid = table.Column<Guid>(type: "uuid", nullable: false),
                    action = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    userid = table.Column<Guid>(type: "uuid", nullable: true),
                    username = table.Column<string>(type: "citext", nullable: true),
                    comment = table.Column<string>(type: "citext", nullable: true),
                    sequence = table.Column<int>(type: "integer", nullable: true),
                    at = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    attachmentfileids = table.Column<string>(type: "text", nullable: false),
                    createdat = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    createdby = table.Column<string>(type: "citext", nullable: true),
                    modifiedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    modifiedby = table.Column<string>(type: "citext", nullable: true),
                    isdeleted = table.Column<bool>(type: "boolean", nullable: false),
                    deletedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    deletedby = table.Column<string>(type: "citext", nullable: true),
                    rowversion = table.Column<byte[]>(type: "bytea", nullable: false),
                    tenantid = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_workflowhistoryentries", x => x.id);
                    table.ForeignKey(
                        name: "FK_workflowhistoryentries_workflowinstances_workflowinstanceid",
                        column: x => x.workflowinstanceid,
                        principalTable: "workflowinstances",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "workflowtasks",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    workflowinstanceid = table.Column<Guid>(type: "uuid", nullable: false),
                    sequence = table.Column<int>(type: "integer", nullable: false),
                    lane = table.Column<int>(type: "integer", nullable: false),
                    stepname = table.Column<string>(type: "citext", nullable: false),
                    assigneeuserid = table.Column<Guid>(type: "uuid", nullable: false),
                    delegatedfromuserid = table.Column<Guid>(type: "uuid", nullable: true),
                    mode = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    status = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    dueat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    actedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    comment = table.Column<string>(type: "citext", nullable: true),
                    requirecomment = table.Column<bool>(type: "boolean", nullable: false),
                    slabreachnotified = table.Column<bool>(type: "boolean", nullable: false),
                    createdat = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    createdby = table.Column<string>(type: "citext", nullable: true),
                    modifiedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    modifiedby = table.Column<string>(type: "citext", nullable: true),
                    isdeleted = table.Column<bool>(type: "boolean", nullable: false),
                    deletedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    deletedby = table.Column<string>(type: "citext", nullable: true),
                    rowversion = table.Column<byte[]>(type: "bytea", nullable: false),
                    tenantid = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_workflowtasks", x => x.id);
                    table.ForeignKey(
                        name: "FK_workflowtasks_workflowinstances_workflowinstanceid",
                        column: x => x.workflowinstanceid,
                        principalTable: "workflowinstances",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "salarycomponentamounts",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    salaryrecordid = table.Column<Guid>(type: "uuid", nullable: false),
                    componentcode = table.Column<string>(type: "citext", nullable: false),
                    amount = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    createdat = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    createdby = table.Column<string>(type: "citext", nullable: true),
                    modifiedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    modifiedby = table.Column<string>(type: "citext", nullable: true),
                    isdeleted = table.Column<bool>(type: "boolean", nullable: false),
                    deletedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    deletedby = table.Column<string>(type: "citext", nullable: true),
                    rowversion = table.Column<byte[]>(type: "bytea", nullable: false),
                    tenantid = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_salarycomponentamounts", x => x.id);
                    table.ForeignKey(
                        name: "FK_salarycomponentamounts_salaryrecords_salaryrecordid",
                        column: x => x.salaryrecordid,
                        principalTable: "salaryrecords",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "paysliplines",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    payslipid = table.Column<Guid>(type: "uuid", nullable: false),
                    componentcode = table.Column<string>(type: "citext", nullable: false),
                    componentname = table.Column<string>(type: "citext", nullable: false),
                    type = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    amount = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    istaxable = table.Column<bool>(type: "boolean", nullable: false),
                    order = table.Column<int>(type: "integer", nullable: false),
                    glaccount = table.Column<string>(type: "citext", nullable: true),
                    note = table.Column<string>(type: "citext", nullable: true),
                    createdat = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    createdby = table.Column<string>(type: "citext", nullable: true),
                    modifiedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    modifiedby = table.Column<string>(type: "citext", nullable: true),
                    isdeleted = table.Column<bool>(type: "boolean", nullable: false),
                    deletedat = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    deletedby = table.Column<string>(type: "citext", nullable: true),
                    rowversion = table.Column<byte[]>(type: "bytea", nullable: false),
                    tenantid = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_paysliplines", x => x.id);
                    table.ForeignKey(
                        name: "FK_paysliplines_payslips_payslipid",
                        column: x => x.payslipid,
                        principalTable: "payslips",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_announcements_tenantid",
                table: "announcements",
                column: "tenantid");

            migrationBuilder.CreateIndex(
                name: "IX_apikeys_prefix",
                table: "apikeys",
                column: "prefix",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_apikeys_tenantid",
                table: "apikeys",
                column: "tenantid");

            migrationBuilder.CreateIndex(
                name: "IX_approvaldelegations_tenantid",
                table: "approvaldelegations",
                column: "tenantid");

            migrationBuilder.CreateIndex(
                name: "IX_assetassignments_assetid",
                table: "assetassignments",
                column: "assetid");

            migrationBuilder.CreateIndex(
                name: "IX_assetassignments_tenantid",
                table: "assetassignments",
                column: "tenantid");

            migrationBuilder.CreateIndex(
                name: "IX_assetcategories_tenantid",
                table: "assetcategories",
                column: "tenantid");

            migrationBuilder.CreateIndex(
                name: "IX_assetrequests_tenantid",
                table: "assetrequests",
                column: "tenantid");

            migrationBuilder.CreateIndex(
                name: "IX_assets_tenantid",
                table: "assets",
                column: "tenantid");

            migrationBuilder.CreateIndex(
                name: "IX_assets_tenantid_currentemployeeid",
                table: "assets",
                columns: new[] { "tenantid", "currentemployeeid" });

            migrationBuilder.CreateIndex(
                name: "IX_assets_tenantid_tag",
                table: "assets",
                columns: new[] { "tenantid", "tag" },
                unique: true,
                filter: "isdeleted = false");

            migrationBuilder.CreateIndex(
                name: "IX_attendancepunches_attendancerecordid",
                table: "attendancepunches",
                column: "attendancerecordid");

            migrationBuilder.CreateIndex(
                name: "IX_attendancepunches_tenantid",
                table: "attendancepunches",
                column: "tenantid");

            migrationBuilder.CreateIndex(
                name: "IX_attendancepunches_tenantid_clientid",
                table: "attendancepunches",
                columns: new[] { "tenantid", "clientid" });

            migrationBuilder.CreateIndex(
                name: "IX_attendancerecords_tenantid",
                table: "attendancerecords",
                column: "tenantid");

            migrationBuilder.CreateIndex(
                name: "IX_attendancerecords_tenantid_employeeid_workdate",
                table: "attendancerecords",
                columns: new[] { "tenantid", "employeeid", "workdate" },
                unique: true,
                filter: "isdeleted = false");

            migrationBuilder.CreateIndex(
                name: "IX_auditlogs_tenantid_at",
                table: "auditlogs",
                columns: new[] { "tenantid", "at" });

            migrationBuilder.CreateIndex(
                name: "IX_auditlogs_tenantid_entitytype_entityid",
                table: "auditlogs",
                columns: new[] { "tenantid", "entitytype", "entityid" });

            migrationBuilder.CreateIndex(
                name: "IX_bankaccounts_employeeid",
                table: "bankaccounts",
                column: "employeeid");

            migrationBuilder.CreateIndex(
                name: "IX_bankaccounts_tenantid",
                table: "bankaccounts",
                column: "tenantid");

            migrationBuilder.CreateIndex(
                name: "IX_biometricdevices_tenantid",
                table: "biometricdevices",
                column: "tenantid");

            migrationBuilder.CreateIndex(
                name: "IX_branches_tenantid",
                table: "branches",
                column: "tenantid");

            migrationBuilder.CreateIndex(
                name: "IX_businessruledefinitions_tenantid",
                table: "businessruledefinitions",
                column: "tenantid");

            migrationBuilder.CreateIndex(
                name: "IX_checklistitems_employeeid",
                table: "checklistitems",
                column: "employeeid");

            migrationBuilder.CreateIndex(
                name: "IX_checklistitems_tenantid",
                table: "checklistitems",
                column: "tenantid");

            migrationBuilder.CreateIndex(
                name: "IX_consentrecords_tenantid",
                table: "consentrecords",
                column: "tenantid");

            migrationBuilder.CreateIndex(
                name: "IX_costcenters_tenantid",
                table: "costcenters",
                column: "tenantid");

            migrationBuilder.CreateIndex(
                name: "IX_countries_code",
                table: "countries",
                column: "code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_customfielddefinitions_tenantid",
                table: "customfielddefinitions",
                column: "tenantid");

            migrationBuilder.CreateIndex(
                name: "IX_dashboards_tenantid_code_owneruserid",
                table: "dashboards",
                columns: new[] { "tenantid", "code", "owneruserid" });

            migrationBuilder.CreateIndex(
                name: "IX_dashboardwidgets_dashboardid",
                table: "dashboardwidgets",
                column: "dashboardid");

            migrationBuilder.CreateIndex(
                name: "IX_datasubjectrequests_tenantid",
                table: "datasubjectrequests",
                column: "tenantid");

            migrationBuilder.CreateIndex(
                name: "IX_departments_tenantid",
                table: "departments",
                column: "tenantid");

            migrationBuilder.CreateIndex(
                name: "IX_dependents_employeeid",
                table: "dependents",
                column: "employeeid");

            migrationBuilder.CreateIndex(
                name: "IX_dependents_tenantid",
                table: "dependents",
                column: "tenantid");

            migrationBuilder.CreateIndex(
                name: "IX_documenttemplates_tenantid",
                table: "documenttemplates",
                column: "tenantid");

            migrationBuilder.CreateIndex(
                name: "IX_employeechangerequests_tenantid",
                table: "employeechangerequests",
                column: "tenantid");

            migrationBuilder.CreateIndex(
                name: "IX_employeedocuments_employeeid",
                table: "employeedocuments",
                column: "employeeid");

            migrationBuilder.CreateIndex(
                name: "IX_employeedocuments_tenantid",
                table: "employeedocuments",
                column: "tenantid");

            migrationBuilder.CreateIndex(
                name: "IX_employees_tenantid",
                table: "employees",
                column: "tenantid");

            migrationBuilder.CreateIndex(
                name: "IX_employees_tenantid_departmentid_status",
                table: "employees",
                columns: new[] { "tenantid", "departmentid", "status" });

            migrationBuilder.CreateIndex(
                name: "IX_employees_tenantid_employeenumber",
                table: "employees",
                columns: new[] { "tenantid", "employeenumber" },
                unique: true,
                filter: "isdeleted = false");

            migrationBuilder.CreateIndex(
                name: "IX_employees_tenantid_managerid",
                table: "employees",
                columns: new[] { "tenantid", "managerid" });

            migrationBuilder.CreateIndex(
                name: "IX_employees_tenantid_workemail",
                table: "employees",
                columns: new[] { "tenantid", "workemail" });

            migrationBuilder.CreateIndex(
                name: "IX_employmentcontracts_employeeid",
                table: "employmentcontracts",
                column: "employeeid");

            migrationBuilder.CreateIndex(
                name: "IX_employmentcontracts_tenantid",
                table: "employmentcontracts",
                column: "tenantid");

            migrationBuilder.CreateIndex(
                name: "IX_exchangerates_fromcurrency_tocurrency_effectivedate",
                table: "exchangerates",
                columns: new[] { "fromcurrency", "tocurrency", "effectivedate" });

            migrationBuilder.CreateIndex(
                name: "IX_exportjobs_tenantid",
                table: "exportjobs",
                column: "tenantid");

            migrationBuilder.CreateIndex(
                name: "IX_grades_tenantid",
                table: "grades",
                column: "tenantid");

            migrationBuilder.CreateIndex(
                name: "IX_grouppermissions_tenantid",
                table: "grouppermissions",
                column: "tenantid");

            migrationBuilder.CreateIndex(
                name: "IX_grouppermissions_usergroupid",
                table: "grouppermissions",
                column: "usergroupid");

            migrationBuilder.CreateIndex(
                name: "IX_holidaycalendars_tenantid",
                table: "holidaycalendars",
                column: "tenantid");

            migrationBuilder.CreateIndex(
                name: "IX_holidays_holidaycalendarid",
                table: "holidays",
                column: "holidaycalendarid");

            migrationBuilder.CreateIndex(
                name: "IX_holidays_tenantid",
                table: "holidays",
                column: "tenantid");

            migrationBuilder.CreateIndex(
                name: "IX_idempotencyrecords_tenantid_key",
                table: "idempotencyrecords",
                columns: new[] { "tenantid", "key" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_importjobs_tenantid",
                table: "importjobs",
                column: "tenantid");

            migrationBuilder.CreateIndex(
                name: "IX_invoicelines_invoiceid",
                table: "invoicelines",
                column: "invoiceid");

            migrationBuilder.CreateIndex(
                name: "IX_invoices_number",
                table: "invoices",
                column: "number",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_invoices_tenantid",
                table: "invoices",
                column: "tenantid");

            migrationBuilder.CreateIndex(
                name: "IX_jobassignments_employeeid",
                table: "jobassignments",
                column: "employeeid");

            migrationBuilder.CreateIndex(
                name: "IX_jobassignments_tenantid",
                table: "jobassignments",
                column: "tenantid");

            migrationBuilder.CreateIndex(
                name: "IX_leaveledgerentries_tenantid",
                table: "leaveledgerentries",
                column: "tenantid");

            migrationBuilder.CreateIndex(
                name: "IX_leaveledgerentries_tenantid_employeeid_leavetypeid_year",
                table: "leaveledgerentries",
                columns: new[] { "tenantid", "employeeid", "leavetypeid", "year" });

            migrationBuilder.CreateIndex(
                name: "IX_leaveledgerentries_tenantid_referenceid",
                table: "leaveledgerentries",
                columns: new[] { "tenantid", "referenceid" });

            migrationBuilder.CreateIndex(
                name: "IX_leavepolicies_tenantid",
                table: "leavepolicies",
                column: "tenantid");

            migrationBuilder.CreateIndex(
                name: "IX_leaverequests_tenantid",
                table: "leaverequests",
                column: "tenantid");

            migrationBuilder.CreateIndex(
                name: "IX_leaverequests_tenantid_employeeid_startdate",
                table: "leaverequests",
                columns: new[] { "tenantid", "employeeid", "startdate" });

            migrationBuilder.CreateIndex(
                name: "IX_leavetypes_tenantid",
                table: "leavetypes",
                column: "tenantid");

            migrationBuilder.CreateIndex(
                name: "IX_legalentities_tenantid",
                table: "legalentities",
                column: "tenantid");

            migrationBuilder.CreateIndex(
                name: "IX_letterrequests_tenantid",
                table: "letterrequests",
                column: "tenantid");

            migrationBuilder.CreateIndex(
                name: "IX_listviews_tenantid",
                table: "listviews",
                column: "tenantid");

            migrationBuilder.CreateIndex(
                name: "IX_loanrepayments_loanid",
                table: "loanrepayments",
                column: "loanid");

            migrationBuilder.CreateIndex(
                name: "IX_loanrepayments_tenantid",
                table: "loanrepayments",
                column: "tenantid");

            migrationBuilder.CreateIndex(
                name: "IX_loans_tenantid",
                table: "loans",
                column: "tenantid");

            migrationBuilder.CreateIndex(
                name: "IX_loginhistory_tenantid_userid_at",
                table: "loginhistory",
                columns: new[] { "tenantid", "userid", "at" });

            migrationBuilder.CreateIndex(
                name: "IX_lookuptypes_tenantid_code",
                table: "lookuptypes",
                columns: new[] { "tenantid", "code" });

            migrationBuilder.CreateIndex(
                name: "IX_lookupvalues_lookuptypeid",
                table: "lookupvalues",
                column: "lookuptypeid");

            migrationBuilder.CreateIndex(
                name: "IX_maintenancerecords_assetid",
                table: "maintenancerecords",
                column: "assetid");

            migrationBuilder.CreateIndex(
                name: "IX_maintenancerecords_tenantid",
                table: "maintenancerecords",
                column: "tenantid");

            migrationBuilder.CreateIndex(
                name: "IX_menuitems_tenantid_key",
                table: "menuitems",
                columns: new[] { "tenantid", "key" });

            migrationBuilder.CreateIndex(
                name: "IX_notifications_tenantid",
                table: "notifications",
                column: "tenantid");

            migrationBuilder.CreateIndex(
                name: "IX_notifications_tenantid_userid_isread",
                table: "notifications",
                columns: new[] { "tenantid", "userid", "isread" });

            migrationBuilder.CreateIndex(
                name: "IX_numbersequences_tenantid",
                table: "numbersequences",
                column: "tenantid");

            migrationBuilder.CreateIndex(
                name: "IX_numbersequences_tenantid_code",
                table: "numbersequences",
                columns: new[] { "tenantid", "code" },
                unique: true,
                filter: "isdeleted = false");

            migrationBuilder.CreateIndex(
                name: "IX_outboxmessages_processedon_occurredon",
                table: "outboxmessages",
                columns: new[] { "processedon", "occurredon" });

            migrationBuilder.CreateIndex(
                name: "IX_overtimerules_tenantid",
                table: "overtimerules",
                column: "tenantid");

            migrationBuilder.CreateIndex(
                name: "IX_paycomponents_tenantid",
                table: "paycomponents",
                column: "tenantid");

            migrationBuilder.CreateIndex(
                name: "IX_paycomponents_tenantid_code_countrycode",
                table: "paycomponents",
                columns: new[] { "tenantid", "code", "countrycode" });

            migrationBuilder.CreateIndex(
                name: "IX_payrolladjustments_tenantid",
                table: "payrolladjustments",
                column: "tenantid");

            migrationBuilder.CreateIndex(
                name: "IX_payrollruns_tenantid",
                table: "payrollruns",
                column: "tenantid");

            migrationBuilder.CreateIndex(
                name: "IX_payrollruns_tenantid_legalentityid_year_month",
                table: "payrollruns",
                columns: new[] { "tenantid", "legalentityid", "year", "month" });

            migrationBuilder.CreateIndex(
                name: "IX_paysliplines_payslipid",
                table: "paysliplines",
                column: "payslipid");

            migrationBuilder.CreateIndex(
                name: "IX_paysliplines_tenantid",
                table: "paysliplines",
                column: "tenantid");

            migrationBuilder.CreateIndex(
                name: "IX_payslips_payrollrunid",
                table: "payslips",
                column: "payrollrunid");

            migrationBuilder.CreateIndex(
                name: "IX_payslips_tenantid",
                table: "payslips",
                column: "tenantid");

            migrationBuilder.CreateIndex(
                name: "IX_payslips_tenantid_employeeid",
                table: "payslips",
                columns: new[] { "tenantid", "employeeid" });

            migrationBuilder.CreateIndex(
                name: "IX_planprices_planid",
                table: "planprices",
                column: "planid");

            migrationBuilder.CreateIndex(
                name: "IX_plans_code",
                table: "plans",
                column: "code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_positions_tenantid",
                table: "positions",
                column: "tenantid");

            migrationBuilder.CreateIndex(
                name: "IX_pushsubscriptions_tenantid",
                table: "pushsubscriptions",
                column: "tenantid");

            migrationBuilder.CreateIndex(
                name: "IX_refreshtokens_tokenhash",
                table: "refreshtokens",
                column: "tokenhash",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_refreshtokens_userid_familyid",
                table: "refreshtokens",
                columns: new[] { "userid", "familyid" });

            migrationBuilder.CreateIndex(
                name: "IX_regularizationrequests_tenantid",
                table: "regularizationrequests",
                column: "tenantid");

            migrationBuilder.CreateIndex(
                name: "IX_reportdefinitions_tenantid_code",
                table: "reportdefinitions",
                columns: new[] { "tenantid", "code" });

            migrationBuilder.CreateIndex(
                name: "IX_reportsubscriptions_tenantid",
                table: "reportsubscriptions",
                column: "tenantid");

            migrationBuilder.CreateIndex(
                name: "IX_requesttypes_tenantid",
                table: "requesttypes",
                column: "tenantid");

            migrationBuilder.CreateIndex(
                name: "IX_roleclaims_roleid",
                table: "roleclaims",
                column: "roleid");

            migrationBuilder.CreateIndex(
                name: "RoleNameIndex",
                table: "roles",
                column: "normalizedname",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_salarycomponentamounts_salaryrecordid",
                table: "salarycomponentamounts",
                column: "salaryrecordid");

            migrationBuilder.CreateIndex(
                name: "IX_salarycomponentamounts_tenantid",
                table: "salarycomponentamounts",
                column: "tenantid");

            migrationBuilder.CreateIndex(
                name: "IX_salaryrecords_employeeid",
                table: "salaryrecords",
                column: "employeeid");

            migrationBuilder.CreateIndex(
                name: "IX_salaryrecords_tenantid",
                table: "salaryrecords",
                column: "tenantid");

            migrationBuilder.CreateIndex(
                name: "IX_salarystructurelines_salarystructureid",
                table: "salarystructurelines",
                column: "salarystructureid");

            migrationBuilder.CreateIndex(
                name: "IX_salarystructurelines_tenantid",
                table: "salarystructurelines",
                column: "tenantid");

            migrationBuilder.CreateIndex(
                name: "IX_salarystructures_tenantid",
                table: "salarystructures",
                column: "tenantid");

            migrationBuilder.CreateIndex(
                name: "IX_servicerequests_tenantid",
                table: "servicerequests",
                column: "tenantid");

            migrationBuilder.CreateIndex(
                name: "IX_settingdefinitions_key",
                table: "settingdefinitions",
                column: "key",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_settingvalues_tenantid_key_effectivefrom",
                table: "settingvalues",
                columns: new[] { "tenantid", "key", "effectivefrom" });

            migrationBuilder.CreateIndex(
                name: "IX_shiftassignments_tenantid",
                table: "shiftassignments",
                column: "tenantid");

            migrationBuilder.CreateIndex(
                name: "IX_shifts_tenantid",
                table: "shifts",
                column: "tenantid");

            migrationBuilder.CreateIndex(
                name: "IX_storedfiles_tenantid",
                table: "storedfiles",
                column: "tenantid");

            migrationBuilder.CreateIndex(
                name: "IX_storedfiles_tenantid_ownerentitytype_ownerentityid",
                table: "storedfiles",
                columns: new[] { "tenantid", "ownerentitytype", "ownerentityid" });

            migrationBuilder.CreateIndex(
                name: "IX_subscriptions_tenantid",
                table: "subscriptions",
                column: "tenantid");

            migrationBuilder.CreateIndex(
                name: "IX_teams_tenantid",
                table: "teams",
                column: "tenantid");

            migrationBuilder.CreateIndex(
                name: "IX_tenants_subdomain",
                table: "tenants",
                column: "subdomain",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_timesheetentries_tenantid",
                table: "timesheetentries",
                column: "tenantid");

            migrationBuilder.CreateIndex(
                name: "IX_timesheetentries_timesheetid",
                table: "timesheetentries",
                column: "timesheetid");

            migrationBuilder.CreateIndex(
                name: "IX_timesheets_tenantid",
                table: "timesheets",
                column: "tenantid");

            migrationBuilder.CreateIndex(
                name: "IX_translationoverrides_tenantid",
                table: "translationoverrides",
                column: "tenantid");

            migrationBuilder.CreateIndex(
                name: "IX_translationoverrides_tenantid_language_key",
                table: "translationoverrides",
                columns: new[] { "tenantid", "language", "key" });

            migrationBuilder.CreateIndex(
                name: "IX_userclaims_userid",
                table: "userclaims",
                column: "userid");

            migrationBuilder.CreateIndex(
                name: "IX_usergroupmembers_tenantid",
                table: "usergroupmembers",
                column: "tenantid");

            migrationBuilder.CreateIndex(
                name: "IX_usergroupmembers_tenantid_userid",
                table: "usergroupmembers",
                columns: new[] { "tenantid", "userid" });

            migrationBuilder.CreateIndex(
                name: "IX_usergroupmembers_usergroupid",
                table: "usergroupmembers",
                column: "usergroupid");

            migrationBuilder.CreateIndex(
                name: "IX_usergroups_tenantid",
                table: "usergroups",
                column: "tenantid");

            migrationBuilder.CreateIndex(
                name: "IX_usergroups_tenantid_code",
                table: "usergroups",
                columns: new[] { "tenantid", "code" });

            migrationBuilder.CreateIndex(
                name: "IX_userlogins_userid",
                table: "userlogins",
                column: "userid");

            migrationBuilder.CreateIndex(
                name: "IX_userroles_roleid",
                table: "userroles",
                column: "roleid");

            migrationBuilder.CreateIndex(
                name: "EmailIndex",
                table: "users",
                column: "normalizedemail");

            migrationBuilder.CreateIndex(
                name: "IX_users_tenantid_employeeid",
                table: "users",
                columns: new[] { "tenantid", "employeeid" });

            migrationBuilder.CreateIndex(
                name: "IX_users_tenantid_normalizedemail",
                table: "users",
                columns: new[] { "tenantid", "normalizedemail" });

            migrationBuilder.CreateIndex(
                name: "UserNameIndex",
                table: "users",
                column: "normalizedusername",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_webhookdeliveries_tenantid",
                table: "webhookdeliveries",
                column: "tenantid");

            migrationBuilder.CreateIndex(
                name: "IX_webhooksubscriptions_tenantid",
                table: "webhooksubscriptions",
                column: "tenantid");

            migrationBuilder.CreateIndex(
                name: "IX_workflowdefinitions_tenantid",
                table: "workflowdefinitions",
                column: "tenantid");

            migrationBuilder.CreateIndex(
                name: "IX_workflowhistoryentries_tenantid",
                table: "workflowhistoryentries",
                column: "tenantid");

            migrationBuilder.CreateIndex(
                name: "IX_workflowhistoryentries_workflowinstanceid",
                table: "workflowhistoryentries",
                column: "workflowinstanceid");

            migrationBuilder.CreateIndex(
                name: "IX_workflowinstances_tenantid",
                table: "workflowinstances",
                column: "tenantid");

            migrationBuilder.CreateIndex(
                name: "IX_workflowinstances_tenantid_initiatoruserid_status",
                table: "workflowinstances",
                columns: new[] { "tenantid", "initiatoruserid", "status" });

            migrationBuilder.CreateIndex(
                name: "IX_workflowinstances_tenantid_subjecttype_subjectid",
                table: "workflowinstances",
                columns: new[] { "tenantid", "subjecttype", "subjectid" });

            migrationBuilder.CreateIndex(
                name: "IX_workflowstepdefinitions_tenantid",
                table: "workflowstepdefinitions",
                column: "tenantid");

            migrationBuilder.CreateIndex(
                name: "IX_workflowstepdefinitions_workflowdefinitionid",
                table: "workflowstepdefinitions",
                column: "workflowdefinitionid");

            migrationBuilder.CreateIndex(
                name: "IX_workflowtasks_tenantid",
                table: "workflowtasks",
                column: "tenantid");

            migrationBuilder.CreateIndex(
                name: "IX_workflowtasks_tenantid_assigneeuserid_status",
                table: "workflowtasks",
                columns: new[] { "tenantid", "assigneeuserid", "status" });

            migrationBuilder.CreateIndex(
                name: "IX_workflowtasks_workflowinstanceid",
                table: "workflowtasks",
                column: "workflowinstanceid");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "announcements");

            migrationBuilder.DropTable(
                name: "apikeys");

            migrationBuilder.DropTable(
                name: "approvaldelegations");

            migrationBuilder.DropTable(
                name: "assetassignments");

            migrationBuilder.DropTable(
                name: "assetcategories");

            migrationBuilder.DropTable(
                name: "assetrequests");

            migrationBuilder.DropTable(
                name: "attendancepunches");

            migrationBuilder.DropTable(
                name: "auditlogs");

            migrationBuilder.DropTable(
                name: "bankaccounts");

            migrationBuilder.DropTable(
                name: "biometricdevices");

            migrationBuilder.DropTable(
                name: "branches");

            migrationBuilder.DropTable(
                name: "businessruledefinitions");

            migrationBuilder.DropTable(
                name: "checklistitems");

            migrationBuilder.DropTable(
                name: "consentrecords");

            migrationBuilder.DropTable(
                name: "costcenters");

            migrationBuilder.DropTable(
                name: "countries");

            migrationBuilder.DropTable(
                name: "customfielddefinitions");

            migrationBuilder.DropTable(
                name: "dashboardwidgets");

            migrationBuilder.DropTable(
                name: "datasubjectrequests");

            migrationBuilder.DropTable(
                name: "departments");

            migrationBuilder.DropTable(
                name: "dependents");

            migrationBuilder.DropTable(
                name: "documenttemplates");

            migrationBuilder.DropTable(
                name: "employeechangerequests");

            migrationBuilder.DropTable(
                name: "employeedocuments");

            migrationBuilder.DropTable(
                name: "employmentcontracts");

            migrationBuilder.DropTable(
                name: "exchangerates");

            migrationBuilder.DropTable(
                name: "exportjobs");

            migrationBuilder.DropTable(
                name: "formlayouts");

            migrationBuilder.DropTable(
                name: "grades");

            migrationBuilder.DropTable(
                name: "grouppermissions");

            migrationBuilder.DropTable(
                name: "holidays");

            migrationBuilder.DropTable(
                name: "idempotencyrecords");

            migrationBuilder.DropTable(
                name: "importjobs");

            migrationBuilder.DropTable(
                name: "invoicelines");

            migrationBuilder.DropTable(
                name: "jobassignments");

            migrationBuilder.DropTable(
                name: "leaveledgerentries");

            migrationBuilder.DropTable(
                name: "leavepolicies");

            migrationBuilder.DropTable(
                name: "leaverequests");

            migrationBuilder.DropTable(
                name: "leavetypes");

            migrationBuilder.DropTable(
                name: "legalentities");

            migrationBuilder.DropTable(
                name: "letterrequests");

            migrationBuilder.DropTable(
                name: "listviews");

            migrationBuilder.DropTable(
                name: "loanrepayments");

            migrationBuilder.DropTable(
                name: "loginhistory");

            migrationBuilder.DropTable(
                name: "lookupvalues");

            migrationBuilder.DropTable(
                name: "maintenancerecords");

            migrationBuilder.DropTable(
                name: "menuitems");

            migrationBuilder.DropTable(
                name: "notifications");

            migrationBuilder.DropTable(
                name: "notificationtemplates");

            migrationBuilder.DropTable(
                name: "numbersequences");

            migrationBuilder.DropTable(
                name: "outboxmessages");

            migrationBuilder.DropTable(
                name: "overtimerules");

            migrationBuilder.DropTable(
                name: "paycomponents");

            migrationBuilder.DropTable(
                name: "payrolladjustments");

            migrationBuilder.DropTable(
                name: "paysliplines");

            migrationBuilder.DropTable(
                name: "planprices");

            migrationBuilder.DropTable(
                name: "positions");

            migrationBuilder.DropTable(
                name: "pushsubscriptions");

            migrationBuilder.DropTable(
                name: "refreshtokens");

            migrationBuilder.DropTable(
                name: "regularizationrequests");

            migrationBuilder.DropTable(
                name: "reportdefinitions");

            migrationBuilder.DropTable(
                name: "reportsubscriptions");

            migrationBuilder.DropTable(
                name: "requesttypes");

            migrationBuilder.DropTable(
                name: "roleclaims");

            migrationBuilder.DropTable(
                name: "salarycomponentamounts");

            migrationBuilder.DropTable(
                name: "salarystructurelines");

            migrationBuilder.DropTable(
                name: "servicerequests");

            migrationBuilder.DropTable(
                name: "settingdefinitions");

            migrationBuilder.DropTable(
                name: "settingvalues");

            migrationBuilder.DropTable(
                name: "shiftassignments");

            migrationBuilder.DropTable(
                name: "shifts");

            migrationBuilder.DropTable(
                name: "storedfiles");

            migrationBuilder.DropTable(
                name: "subscriptions");

            migrationBuilder.DropTable(
                name: "teams");

            migrationBuilder.DropTable(
                name: "tenants");

            migrationBuilder.DropTable(
                name: "timesheetentries");

            migrationBuilder.DropTable(
                name: "translationoverrides");

            migrationBuilder.DropTable(
                name: "userclaims");

            migrationBuilder.DropTable(
                name: "usergroupmembers");

            migrationBuilder.DropTable(
                name: "userlogins");

            migrationBuilder.DropTable(
                name: "userroles");

            migrationBuilder.DropTable(
                name: "usertokens");

            migrationBuilder.DropTable(
                name: "webhookdeliveries");

            migrationBuilder.DropTable(
                name: "webhooksubscriptions");

            migrationBuilder.DropTable(
                name: "workflowhistoryentries");

            migrationBuilder.DropTable(
                name: "workflowstepdefinitions");

            migrationBuilder.DropTable(
                name: "workflowtasks");

            migrationBuilder.DropTable(
                name: "attendancerecords");

            migrationBuilder.DropTable(
                name: "dashboards");

            migrationBuilder.DropTable(
                name: "holidaycalendars");

            migrationBuilder.DropTable(
                name: "invoices");

            migrationBuilder.DropTable(
                name: "loans");

            migrationBuilder.DropTable(
                name: "lookuptypes");

            migrationBuilder.DropTable(
                name: "assets");

            migrationBuilder.DropTable(
                name: "payslips");

            migrationBuilder.DropTable(
                name: "plans");

            migrationBuilder.DropTable(
                name: "salaryrecords");

            migrationBuilder.DropTable(
                name: "salarystructures");

            migrationBuilder.DropTable(
                name: "timesheets");

            migrationBuilder.DropTable(
                name: "usergroups");

            migrationBuilder.DropTable(
                name: "roles");

            migrationBuilder.DropTable(
                name: "users");

            migrationBuilder.DropTable(
                name: "workflowdefinitions");

            migrationBuilder.DropTable(
                name: "workflowinstances");

            migrationBuilder.DropTable(
                name: "payrollruns");

            migrationBuilder.DropTable(
                name: "employees");
        }
    }
}
