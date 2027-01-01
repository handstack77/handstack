import { randomBytes } from 'node:crypto';

const baseUrl = process.env.HANDSTACK_URL || 'http://localhost:8421';

const toFields = (row) => Object.entries(row || {}).map(([id, value]) => ({ id, value }));

export async function execute(projectID, transactionID, functionID, options = {}) {
    const inputs = (options.inputs || [{ type: 'Row', rows: [{}] }]).map((input) => ({ type: input.type, rows: input.rows.length > 0 ? input.rows : [{ DefaultEmpty: '' }] }));
    const outputs = options.outputs || [];
    const endpoint = options.endpoint || 'transaction';
    const commandType = options.commandType || 'D';
    const screenID = options.screenID || transactionID;
    const now = new Date();
    const requestID = ('LD' + 'HDS'.padStart(8, '0') + projectID.padStart(3, '0') + transactionID + functionID + 'W' + randomBytes(3).toString('hex') + now.toTimeString().slice(0, 8).replaceAll(':', '')).toUpperCase();

    const body = {
        accessToken: options.accessToken || '',
        action: 'SYN',
        kind: 'BIZ',
        clientTag: 'HANDSTACK|WebClient|ack|D',
        loadOptions: { encryptionType: 'P', encryptionKey: 'G', platform: 'node' },
        requestID,
        version: '001',
        environment: 'D',
        system: {
            programID: 'HDS', moduleID: 'view', version: '1.0.0',
            routes: [{ systemID: 'HANDSTACK', requestTick: now.getTime() }],
            localeID: 'ko-KR', hostName: new URL(baseUrl).host, pathName: `/view/${projectID}/${screenID}.html`, deviceID: 'DEMO'
        },
        interface: { devicePlatform: 'node', interfaceID: 'WEB', sourceIP: '127.0.0.1', sourcePort: 0, sourceMAC: '', connectionType: '4g', timeout: 180000 },
        transaction: {
            globalID: requestID, businessID: projectID, transactionID, functionID, commandType,
            simulationType: 'P', terminalGroupID: '', operatorID: options.operatorID || 'demo', screenID,
            startTraceID: '', dataFormat: 'J', compressionYN: 'N', transactionToken: ''
        },
        payLoad: {
            property: {},
            dataMapInterface: `${inputs.map((p) => p.type).join(',')}|${outputs.join(',')}`,
            dataMapCount: inputs.map((p) => p.rows.length),
            dataMapSet: inputs.flatMap((p) => p.rows.map(toFields))
        }
    };

    const response = await fetch(`${baseUrl}/transact/api/${endpoint}/execute`, {
        method: 'POST',
        headers: { 'Content-Type': 'application/json', 'Server-SystemID': 'HANDSTACK', 'Server-BusinessID': projectID, Origin: baseUrl, Referer: `${baseUrl}/view/${projectID}/${screenID}.html` },
        body: JSON.stringify(body)
    });

    if (response.status !== 200) {
        return { ok: false, error: `HTTP ${response.status}`, data: [] };
    }

    const json = await response.json();
    if (json.acknowledge !== 1) {
        return { ok: false, error: json.exceptionText || '알 수 없는 오류', data: [] };
    }

    const dataSet = json.result?.dataSet || [];
    return { ok: true, error: null, data: dataSet.map((p) => p.value), ids: dataSet.map((p) => p.id) };
}
