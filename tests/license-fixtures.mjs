import {generateKeyPairSync,sign} from 'node:crypto';
import {writeFileSync} from 'node:fs';
const {privateKey,publicKey}=generateKeyPairSync('ed25519');
const base={productId:'codex-quota-guard',licenseId:'3b6e841a-2dd5-4012-b2ee-bd1ac714c291',deviceHash:'a'.repeat(64),issuedAt:'2026-10-10T01:00:00.000Z',type:'perpetual',generation:1};
const ticket=changes=>{const payload=Buffer.from(JSON.stringify({...base,...changes}));return {payload:payload.toString('base64'),signature:sign(null,payload,privateKey).toString('base64')};};
const valid=ticket({}),tamper={...valid,signature:Buffer.alloc(64).toString('base64')},forged={...valid,payload:Buffer.from(JSON.stringify({...base,deviceHash:'b'.repeat(64)})).toString('base64')};
const status=changes=>ticket({kind:'quota-license-status',status:'active',nonce:'c'.repeat(64),...changes});
writeFileSync(process.argv[2],JSON.stringify({publicKey:publicKey.export({type:'spki',format:'der'}).subarray(-32).toString('base64'),valid,tamper,forged,wrongProduct:ticket({productId:'other'}),wrongType:ticket({type:'trial'}),statusActive:status({}),statusRefund:status({status:'revoked',reason:'refund'}),statusUnknown:status({status:'revoked',reason:'network_error'})}));
