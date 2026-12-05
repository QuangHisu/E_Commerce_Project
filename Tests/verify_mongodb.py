"""Requires .NET 9, Python, pymongo and a disposable MongoDB replica-set test server."""
import contextlib
import datetime
import hashlib
import os
from pathlib import Path
import subprocess
import tempfile
import time
import uuid
from pymongo import MongoClient
import http_cases as cases

ROOT = Path(__file__).resolve().parents[1]
APP = ROOT / 'E_Commerce_Project'
DOTNET = os.environ.get('DOTNET', 'dotnet')
URI = os.environ.get('MONGODB_TEST_URI', 'mongodb://localhost:27017/?replicaSet=rs0')
cases.BASE = 'http://127.0.0.1:5279'
client = MongoClient(URI, serverSelectionTimeoutMS=10000)

@contextlib.contextmanager
def server(env):
    with tempfile.TemporaryFile(mode='w+') as log:
        p = subprocess.Popen([DOTNET, str(APP/'bin/Debug/net9.0/E_Commerce_Project.dll')],
                             cwd=APP, env=env, stdout=log, stderr=log)
        try:
            for _ in range(300):
                if p.poll() is not None: raise RuntimeError('Application exited during startup')
                try:
                    if cases.Client().request('/')[0] == 200: break
                except (OSError, ConnectionError): pass
                time.sleep(.1)
            else: raise RuntimeError('Server did not start')
            yield
        except Exception:
            log.seek(0)
            print(log.read()[-5000:])
            raise
        finally:
            p.terminate()
            p.wait(timeout=15)

def run(mode, fn):
    name = 'ECommerce_HttpTest_' + uuid.uuid4().hex
    env = {**os.environ, 'ASPNETCORE_ENVIRONMENT':'Development', 'ASPNETCORE_URLS':cases.BASE,
           'MongoDB__ConnectionString':URI, 'MongoDB__DatabaseName':name,
           'Seed__Password':'CampusDemo!2026', 'Payments__Mode':mode, 'Payments__BaseUrl':cases.BASE,
           'Stripe__SecretKey':'', 'Stripe__PublishableKey':'', 'Stripe__WebhookSecret':'whsec_local_test',
           'Email__ApiKey':'', 'Email__From':''}
    try:
        subprocess.run([DOTNET,str(APP/'bin/Debug/net9.0/E_Commerce_Project.dll'),'--seed'],
                       cwd=APP, env=env, check=True)
        if fn is persistence:
            fn(env, client[name])
        else:
            with server(env): fn()
    finally:
        # Never use the application's configured database: only delete our unique test database.
        client.drop_database(name)

def persistence(env, db):
    buyer = cases.Client()
    second = cases.Client()
    raw = 'review-token-' + uuid.uuid4().hex
    with server(env):
        buyer.login('buyer@campus.example')
        buyer.post('/Account/Profile', {'FullName':'Persistent Buyer','Contact':'persist@example.com'})
        buyer.post('/Cart/Add', {'id':'notebook','quantity':1})
        _, h, _ = buyer.post('/Checkout/Start', {})
        order_id = h['Location'].split('/')[-1]
        second.login('buyer2@campus.example')
        second.post('/Cart/Add', {'id':'pens','quantity':2})
        assert db.Users.count_documents({}) == 10
        assert db.Products.count_documents({}) == 50
        assert db.Orders.find_one({'_id':order_id})['PaymentStatus'] == 'Pending'
        db.PasswordResets.replace_one({'_id':'buyer-1'}, {'_id':'buyer-1',
            'Hash':hashlib.sha256(raw.encode()).hexdigest().upper(),
            'ExpiresAt':datetime.datetime.now(datetime.timezone.utc)+datetime.timedelta(minutes=20)}, upsert=True)
    with server(env):
        assert 'Persistent Buyer' in buyer.page('/Account/Profile')
        assert order_id in buyer.page('/Orders')
        assert 'Pen Set' in second.page('/Cart')
        resetter = cases.Client()
        code, _, _ = resetter.post('/Account/ResetPassword', {
            'UserId':'buyer-1','Token':raw,'Password':'PersistentNew!2026','ConfirmPassword':'PersistentNew!2026'})
        assert code == 302
        assert buyer.request('/Account/Profile')[0] == 302
        assert db.PasswordResets.find_one({'_id':'buyer-1'}) is None
    with server(env):
        fresh = cases.Client()
        fresh.login('buyer@campus.example','PersistentNew!2026')
        assert 'Persistent Buyer' in fresh.page('/Account/Profile')
        assert order_id in fresh.page('/Orders')
        code, _, body = fresh.post('/Account/ResetPassword', {
            'UserId':'buyer-1','Token':raw,'Password':'AnotherPassword!2026','ConfirmPassword':'AnotherPassword!2026'})
        assert code == 200 and 'invalid or expired' in body
    print('PASS: application-process restart preserves accounts/profile/password, carts, orders and reset tokens; old sessions invalidated; used token stays unusable after restart.')

if __name__ == '__main__':
    subprocess.run([DOTNET,'build',str(APP/'E_Commerce_Project.csproj'),'--nologo'],check=True)
    run('Demo', cases.test_demo)
    run('Stripe', cases.test_stripe_missing)
    run('Stripe', cases.test_recovery)
    run('Demo', persistence)
