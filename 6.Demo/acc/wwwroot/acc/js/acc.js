'use strict';
let $acc = {
    storageKey: 'acc-actor',

    async start(onReady) {
        const errorMessage = $demo.errorMessage;
        $demo.errorMessage = (errorText) => {
            const rules = [...String(errorText || '').matchAll(/규칙 위반: ([^;'\r\n]+)/g)].map((match) => match[1]);
            return rules.length > 0 ? rules.join('\n') : errorMessage(errorText);
        };

        await $demo.start('acc', async () => {
            await $acc.loadActors();
            onReady();
        });
    },

    async loadActors() {
        const [users] = await $demo.call({ transactionID: 'ACC000', functionID: 'LD02', outputs: ['Grid'], noProgress: true }) || [[]];
        const list = syn.$l.get('ddlActor');
        const signedInID = window.bearerToken ? syn.$w.User.UserID : '';
        list.replaceChildren(...users.map((user) => new Option(`${user.UserName} (${user.RoleTitle})`, user.UserID)));
        list.value = signedInID || sessionStorage.getItem($acc.storageKey) || users[0].UserID;
        list.disabled = signedInID != '';
        list.addEventListener('change', () => sessionStorage.setItem($acc.storageKey, list.value));

        const button = syn.$l.get('btnSignIn');
        button.classList.toggle('hidden', signedInID != '');
        button.addEventListener('click', () => $acc.signIn(users.find((user) => user.UserID == list.value)));
    },

    async signIn(user) {
        const response = await fetch('/wwwroot/api/dev-account/sign-in', {
            method: 'POST',
            headers: { 'Content-Type': 'application/json' },
            body: JSON.stringify({ UserNo: user.UserID, UserID: user.UserID, UserName: user.UserName, Roles: [user.RoleName] })
        });
        if (response.status == 404) {
            syn.$w.alert('서버의 개발용 로그인이 꺼져 있습니다. 로그인하지 않아도 선택한 처리자로 실습할 수 있습니다');
            return;
        }

        location.reload();
    },

    run(request) {
        return $demo.call({ outputs: ['Form'], ...request, values: { ActorID: syn.$l.get('ddlActor').value, '#UserID': '', ...request.values } });
    },

    newKey() {
        return syn.$l.guid();
    }
};
