import base64
import hashlib
import hmac
import http.cookiejar
import json
import os
from pathlib import Path
import re
import subprocess
import sys
import tempfile
import time
import urllib.error
import urllib.parse
import urllib.request

ROOT=Path(__file__).resolve().parent
BASE='http://127.0.0.1:5080'
DOTNET=os.environ.get('DOTNET','dotnet')
class NoRedirect(urllib.request.HTTPRedirectHandler):
 def redirect_request(self,*args):return None
class Client:
 def __init__(self):self.opener=urllib.request.build_opener(urllib.request.HTTPCookieProcessor(http.cookiejar.CookieJar()),NoRedirect())
 def request(self,path,data=None,headers=None):
  if isinstance(data,dict):data=urllib.parse.urlencode(data).encode()
  try:r=self.opener.open(urllib.request.Request(BASE+path,data=data,headers=headers or {}),timeout=10)
  except urllib.error.HTTPError as e:r=e
  return r.code,r.headers,r.read().decode(errors='replace')
 def page(self,path):
  code,_,body=self.request(path);assert code==200,(path,code,body[:300]);return body
 def token(self,path='/Account/Login'):
  return re.search(r'name="__RequestVerificationToken" type="hidden" value="([^"]+)"',self.page(path)).group(1)
 def post(self,path,data,page='/Account/Login'):
  return self.request(path,{**data,'__RequestVerificationToken':self.token(page)})
 def login(self,email,password='CampusDemo!2026'):
  code,headers,body=self.post('/Account/Login',{'Email':email,'Password':password,'ReturnUrl':'https://example.com'})
  assert code==302,(code,body[:500]);assert headers['Location'].startswith('/')
 def upload(self,fields,picture):
  boundary='CampusUploadBoundary';parts=[]
  fields={**fields,'__RequestVerificationToken':self.token('/Seller/Edit')}
  for k,v in fields.items():parts.append(f'--{boundary}\r\nContent-Disposition: form-data; name="{k}"\r\n\r\n{v}\r\n'.encode())
  parts.append(f'--{boundary}\r\nContent-Disposition: form-data; name="Picture"; filename="sample.png"\r\nContent-Type: image/png\r\n\r\n'.encode()+picture+b'\r\n')
  parts.append(f'--{boundary}--\r\n'.encode())
  return self.request('/Seller/Edit',b''.join(parts),{'Content-Type':'multipart/form-data; boundary='+boundary})

def test_demo():
 guest=Client();body=guest.page('/Products');assert body.count('class="card h-100"')==50
 for path in re.findall(r'src="(/images/products/[^"]+)"',body):assert guest.request(path)[0]==200
 assert guest.request('/Seller')[0]==302
 assert guest.request('/Account/Login',{'Email':'buyer@campus.example','Password':'CampusDemo!2026'})[0]==400
 buyer=Client();buyer.login('buyer@campus.example')
 seller=Client();seller.login('seller@campus.example')
 seller2=Client();seller2.login('seller2@campus.example')
 admin=Client();admin.login('admin@campus.example')
 for path in ['/Buyer','/Cart','/Orders','/Account/Profile','/Checkout']:buyer.page(path)
 for path in ['/Seller','/Seller/Orders','/Seller/Edit','/Seller/Delete/notebook']:seller.page(path)
 for path in ['/Admin','/Admin/Products','/Admin/Orders','/Admin/Activity']:admin.page(path)
 assert '/Account/AccessDenied' in buyer.request('/Admin')[1]['Location']
 assert seller2.request('/Seller/Edit/notebook')[0]==404
 assert seller2.post('/Seller/Delete',{'id':'notebook'})[0]==404
 bad=guest.post('/Account/Register',{'FullName':'Bad Admin','Email':'bad@example.com','Password':'LongPassword!123','Confirm':'LongPassword!123','Role':'Admin'})
 assert bad[0]==200
 new=Client();assert new.post('/Account/Register',{'FullName':'New Buyer','Email':'new@example.com','Password':'LongPassword!123','Confirm':'LongPassword!123','Role':'Buyer'})[0]==302
 new.login('new@example.com','LongPassword!123')
 buyer.post('/Account/Profile',{'FullName':'Alex Updated','Contact':'pickup@example.com'})
 png=base64.b64decode('iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+jZAAAAABJRU5ErkJggg==')
 fields={'Name':'Test picture product','Description':'Upload check','Category':'Stationery','Price':'3.50','Stock':'4'}
 assert seller.upload(fields,b'not a real image')[0]==200
 assert seller.upload(fields,png)[0]==302
 body=seller.page('/Seller');pid=re.search(r'/Seller/Edit/([a-f0-9]{32})',body).group(1)
 body=guest.page('/Products/Details/'+pid);assert '/uploads/' in body
 fields['Id']=pid;fields['Name']='Edited product';assert seller.post('/Seller/Edit',fields)[0]==302
 assert 'Edited product' in guest.page('/Products/Details/'+pid)
 assert seller.post('/Seller/Delete',{'id':pid})[0]==302
 assert guest.request('/Products/Details/'+pid)[0]==404
 buyer.post('/Cart/Add',{'id':'notebook','quantity':99});assert 'within stock' in buyer.page('/Cart')
 buyer.post('/Cart/Add',{'id':'notebook','quantity':2});buyer.post('/Cart/Add',{'id':'lamp','quantity':1})
 assert '41.00' in buyer.page('/Cart')
 code,headers,_=buyer.post('/Checkout/Start',{});assert code==302
 oid=headers['Location'].split('/')[-1];assert '/Checkout/Demo/' in headers['Location']
 assert '28 available' in guest.page('/Products/Details/notebook')
 assert new.request('/Checkout/Demo/'+oid)[0]==404
 assert new.post('/Checkout/DemoPay',{'id':oid})[0]==404
 assert new.request('/Orders/Details/'+oid)[0]==404
 buyer.post('/Checkout/DemoPay',{'id':oid});buyer.post('/Checkout/DemoPay',{'id':oid})
 assert '<strong>Paid</strong>' in buyer.page('/Orders/Details/'+oid)
 assert '28 available' in guest.page('/Products/Details/notebook')
 assert 'Notebook' in seller.page('/Seller/Orders') and 'Desk Lamp' not in seller.page('/Seller/Orders')
 assert 'Desk Lamp' in seller2.page('/Seller/Orders') and 'Notebook' not in seller2.page('/Seller/Orders')
 seller.post('/Seller/Fulfill',{'id':oid,'status':'Completed'});assert 'Follow Processing' in seller.page('/Seller/Orders')
 seller.post('/Seller/Fulfill',{'id':oid,'status':'Ready for pickup'});seller.post('/Seller/Fulfill',{'id':oid,'status':'Completed'})
 details=buyer.page('/Orders/Details/'+oid);assert 'Completed' in details and 'Processing' in details and 'pickup@example.com' in details
 buyer.post('/Cart/Add',{'id':'pens','quantity':3});code,headers,_=buyer.post('/Checkout/Start',{});cancelid=headers['Location'].split('/')[-1]
 assert '22 available' in guest.page('/Products/Details/pens')
 buyer.post('/Checkout/Cancel',{'id':cancelid});buyer.post('/Checkout/Cancel',{'id':cancelid})
 assert '25 available' in guest.page('/Products/Details/pens')
 buyer.post('/Checkout/DemoPay',{'id':cancelid});assert '<strong>Cancelled</strong>' in buyer.page('/Orders/Details/'+cancelid)
 admin.post('/Admin/Visibility',{'id':'pens','visible':'false'});assert guest.request('/Products/Details/pens')[0]==404
 admin.post('/Admin/Visibility',{'id':'pens','visible':'true'});guest.page('/Products/Details/pens')
 admin.post('/Admin/Status',{'id':'seller-2','active':'false'});assert seller2.request('/Seller')[0]==302;assert guest.request('/Products/Details/lamp')[0]==404
 admin.post('/Admin/Status',{'id':'seller-2','active':'true'});guest.page('/Products/Details/lamp')
 assert oid in admin.page('/Admin/Orders');assert 'Updated pickup status' in admin.page('/Admin/Activity')
 assert 'PasswordHash' not in admin.page('/Admin')
 assert buyer.request('/Cart/Add',{'id':'pens','quantity':1})[0]==400
 assert guest.request('/payments/stripe/webhook',b'{}',{'Content-Type':'application/json'})[0]==400
 body=json.dumps({'type':'ignored.event'});ts=str(int(time.time()));sig=hmac.new(b'whsec_local_test',f'{ts}.{body}'.encode(),hashlib.sha256).hexdigest()
 assert guest.request('/payments/stripe/webhook',body.encode(),{'Stripe-Signature':f't={ts},v1={sig}','Content-Type':'application/json'})[0]==200
 assert guest.request('/payments/stripe/webhook',(body+' ').encode(),{'Stripe-Signature':f't={ts},v1={sig}','Content-Type':'application/json'})[0]==400
 for _ in range(12):
  code,_,_=guest.post('/Account/Login',{'Email':'bad@example.com','Password':'wrong'})
  if code==429:break
 assert code==429
 print('PASS: catalogue/images; registration; login; role/ownership isolation; profile; image upload validation; product CRUD; cart/stock; mixed-seller checkout; idempotent payment/cancellation; fulfillment; moderation; suspension; CSRF; webhook authentication; rate limit.')

def test_recovery():
 c=Client()
 for path in ['/Account/Login','/Account/ForgotPassword','/Account/ResetPassword?userId=test&token=test']:
  body=c.page(path)
  nav=body.split('</header>')[0]
  assert '>Home</a>' in nav and '>Privacy</a>' in nav and '>Products</a>' not in nav
 assert 'Forgot password?' in c.page('/Account/Login')
 assert c.request('/Account/ForgotPassword',{'Email':'buyer@campus.example'})[0]==400
 for address in ['buyer@campus.example','unknown@example.com']:
  code,h,_=c.post('/Account/ForgotPassword',{'Email':address})
  assert code==302 and h['Location']=='/Account/ForgotPasswordConfirmation'
 assert 'If an active account' in c.page('/Account/ForgotPasswordConfirmation')
 assert c.post('/Account/ResetPassword',{'UserId':'buyer-1','Token':'bad','Password':'short','ConfirmPassword':'short'})[0]==200
 code,_,body=c.post('/Account/ResetPassword',{'UserId':'buyer-1','Token':'bad','Password':'LongPassword!2026','ConfirmPassword':'LongPassword!2026'})
 assert code==200 and 'invalid or expired' in body
 print('PASS: recovery pages, public navigation, generic responses, email failure handling, CSRF and reset validation.')

def test_stripe_missing():
 c=Client();c.login('buyer@campus.example');c.post('/Cart/Add',{'id':'notebook','quantity':1});code,h,_=c.post('/Checkout/Start',{});assert code==302
 oid=h['Location'].split('/')[-1];body=c.page(h['Location']);assert 'Configure Stripe:PublishableKey' in body and '<strong>Pending</strong>' in body
 assert c.post('/Checkout/DemoPay',{'id':oid})[0]==404
 assert '29 available' in Client().page('/Products/Details/notebook')
 print('PASS: Stripe without credentials reports configuration error, keeps pending stock reserved, rejects simulated-payment endpoint.')
